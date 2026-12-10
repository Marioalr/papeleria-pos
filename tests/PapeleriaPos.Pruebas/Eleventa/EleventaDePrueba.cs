using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using FirebirdSql.Data.FirebirdClient;
using PapeleriaPos.Eleventa;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Una prueba contra un Firebird de verdad. Solo corre donde hay uno de prueba en esta misma PC (nunca el de la tienda),
/// dicho en la variable <c>PRUEBAS_FIREBIRD</c> como «servidor:puerto» (por ejemplo «127.0.0.1:3055»); la clave va en
/// <c>PRUEBAS_FIREBIRD_CLAVE</c> o es la de omisión de Firebird. Sin la variable se salta.
/// <para>
/// Las bases de prueba las crea el servidor, en su propio disco: en la carpeta temporal de esta PC, o en la que diga
/// <c>PRUEBAS_FIREBIRD_CARPETA</c> si el Firebird corre en un contenedor (por ejemplo «/firebird/data» con
/// jacobalberty/firebird:2.5-ss, publicado solo en 127.0.0.1).
/// </para>
/// <para>
/// En el CI corren en su propio trabajo, «firebird» (<c>.github/workflows/pruebas.yml</c>), con un Firebird 2.5 en un
/// contenedor; en «linux» y «windows» se saltan. Ese trabajo las escoge por la marca <c>Category=Firebird</c> que les pone
/// este atributo, así que toda prueba nueva con <c>[FactConFirebird]</c> entra sola.
/// </para>
/// </summary>
[TraitDiscoverer("PapeleriaPos.Pruebas.Eleventa.MarcaDeFirebird", "PapeleriaPos.Pruebas")]
public sealed class FactConFirebirdAttribute : FactAttribute, ITraitAttribute
{
    public FactConFirebirdAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD")))
            Skip = "Sin Firebird de prueba (variable PRUEBAS_FIREBIRD).";
    }
}

/// <summary>La marca <c>Category=Firebird</c> de cada <see cref="FactConFirebirdAttribute"/>, para escogerlas con <c>--filter</c>.</summary>
public sealed class MarcaDeFirebird : ITraitDiscoverer
{
    public IEnumerable<KeyValuePair<string, string>> GetTraits(IAttributeInfo traitAttribute)
    {
        yield return new("Category", "Firebird");
    }
}

/// <summary>
/// Una base nueva y vacía con las tablas de eleventa (esquema 216) que toca una venta o un ajuste de inventario, con sus mismos tipos, contadores
/// y triggers. Los productos, departamentos y cajas los pone cada prueba; se borra al terminar.
/// </summary>
public sealed class EleventaDePrueba : IAsyncDisposable
{
    private readonly string _cadena;

    public ServidorEleventa Servidor { get; }
    public FbConnection Conexion { get; }

    private EleventaDePrueba(ServidorEleventa servidor, FbConnection conexion)
    {
        Servidor = servidor;
        Conexion = conexion;
        _cadena = servidor.Cadena();
    }

    // Los dos errores de Firebird de una conexión perdida: isc_net_read_err e isc_net_write_err (IscCodes no es pública).
    private const int ConexionPerdidaAlLeer = 335544726;
    private const int ConexionPerdidaAlEscribir = 335544727;
    private const int ReintentosAlCrear = 2;

    // Los dos errores de Firebird al borrar una base que otra conexión tiene abierta: isc_lock_timeout e isc_obj_in_use.
    private const int EsperaDelCandado = 335544510;
    private const int BaseEnUso = 335544453;
    private static readonly TimeSpan EsperaAlBorrar = TimeSpan.FromSeconds(30);

    /// <summary>Las bases que existen ahora (su archivo en el servidor), para que <see cref="EsDePrueba"/> las reconozca.</summary>
    private static readonly ConcurrentDictionary<string, byte> Vivas = new(StringComparer.Ordinal);

    /// <summary>Si es la base de un eleventa de prueba que sigue vivo (<c>Eleventa:Base</c> de un servicio de prueba).</summary>
    public static bool EsDePrueba(string? archivo) => archivo is not null && Vivas.ContainsKey(archivo);

    /// <summary>
    /// Crea la base y le pone el esquema. Si en eso se pierde la conexión, espera un segundo y empieza de nuevo con otro nombre,
    /// hasta <see cref="ReintentosAlCrear"/> veces, y cada vez deja una línea en la salida de la prueba. En el CI, una vez, las
    /// cuatro primeras pruebas perdieron la conexión a la vez justo aquí, y las que siguieron pasaron. Solo aquí: si la conexión
    /// se pierde a media prueba, la prueba falla.
    /// </summary>
    public static async Task<EleventaDePrueba> CrearAsync()
    {
        for (var reintento = 0; ; reintento++)
        {
            var servidor = NuevoServidor();
            FbConnection? conexion = null;
            try
            {
                await FbConnection.CreateDatabaseAsync(servidor.Cadena(), pageSize: 4096, forcedWrites: false);
                conexion = new FbConnection(servidor.Cadena());
                await conexion.OpenAsync();
                foreach (var sentencia in Esquema)
                    await EjecutarAsync(conexion, sentencia);
                // La versión de la base, la de la tienda: el puente solo escribe en una versión probada (VersionDeEleventa).
                await EjecutarAsync(conexion, $"INSERT INTO SCHEMA_INFO (VERSION_DB) VALUES ({VersionDeEleventa.DeLaTienda})");
                Vivas[servidor.Base] = 0;
                return new EleventaDePrueba(servidor, conexion);
            }
            catch (FbException e) when (reintento < ReintentosAlCrear
                && e.Errors.Any(x => x.Number is ConexionPerdidaAlLeer or ConexionPerdidaAlEscribir))
            {
                // Con la consola: el runner la guarda en la salida de la prueba (el .trx; en «dotnet test» desde la verbosidad normal).
                Console.WriteLine($"Se perdió la conexión al crear la base de prueba; reintento {reintento + 1} de {ReintentosAlCrear} " +
                    $"(error {e.ErrorCode}: {e.Message.ReplaceLineEndings(" ")}).");
                await DescartarAsync(conexion, servidor.Cadena());
            }
        }
    }

    private static ServidorEleventa NuevoServidor()
    {
        var variable = Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD")!.Split(':');
        var nombre = $"eleventa-prueba-{Guid.NewGuid():N}.fdb";
        var archivo = Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD_CARPETA") is { Length: > 0 } carpeta
            ? $"{carpeta.TrimEnd('/', '\\')}/{nombre}"
            : Path.Combine(Path.GetTempPath(), nombre);
        return new ServidorEleventa(variable[0], archivo, "SYSDBA",
            Environment.GetEnvironmentVariable("PRUEBAS_FIREBIRD_CLAVE") is { Length: > 0 } clave ? clave : "masterkey",
            variable.Length > 1 ? int.Parse(variable[1]) : 3050);
    }

    // Lo que dejó el intento cortado: la conexión rota y la base a medias. Primero el segundo de espera, para que el servidor vuelva.
    // Borrarla es solo por limpieza y puede fallar de cualquier modo (con la base a medias, el cliente de Firebird llegó a tirar
    // NullReferenceException al borrarla): si falla, se queda en la carpeta de prueba y el reintento sigue con otro nombre.
    private static async Task DescartarAsync(FbConnection? conexion, string cadena)
    {
        try
        {
            if (conexion is not null)
                await conexion.DisposeAsync();
        }
        catch (Exception)
        {
        }
        await Task.Delay(TimeSpan.FromSeconds(1));
        try
        {
            await FbConnection.DropDatabaseAsync(cadena);
        }
        catch (Exception)
        {
        }
    }

    public Task EjecutarAsync(string sql, params (string Nombre, object? Valor)[] parametros) => EjecutarAsync(Conexion, sql, parametros);

    public async Task<object?> ValorAsync(string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = Comando(Conexion, sql, parametros);
        return await comando.ExecuteScalarAsync() is { } valor and not DBNull ? valor : null;
    }

    public async Task<List<Dictionary<string, object?>>> FilasAsync(string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = Comando(Conexion, sql, parametros);
        await using var lector = await comando.ExecuteReaderAsync();
        var filas = new List<Dictionary<string, object?>>();
        while (await lector.ReadAsync())
        {
            var fila = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < lector.FieldCount; i++)
                fila[lector.GetName(i)] = lector.IsDBNull(i) ? null : lector.GetValue(i);
            filas.Add(fila);
        }
        return filas;
    }

    /// <param name="existencia">Su renglón en <c>INVENTARIO_BALANCES</c>; vacío, sin renglón (como el alta de eleventa sin inventario).</param>
    /// <param name="minimo">El inventario mínimo (<c>DINVMINIMO</c>); vacío, como lo deja eleventa en un producto sin mínimo.</param>
    /// <param name="maximo">El máximo (<c>DINVMAXIMO</c>).</param>
    /// <param name="usaInventario"><c>USA_INVENTARIO</c> tal cual: «t», «f», otra letra o vacío.</param>
    public async Task ProductoAsync(int id, string codigo, string nombre, int depto, double costo, double precio, double? existencia, char tipoVenta = 'U',
        double? minimo = null, double? maximo = null, string? usaInventario = "t")
    {
        await EjecutarAsync("""
            INSERT INTO PRODUCTOS (ID, CODIGO, DESCRIPCION, TVENTA, PCOSTO, PVENTA, DEPT, PFINAL, USA_INVENTARIO, DINVMINIMO, DINVMAXIMO)
            VALUES (@id, @codigo, @nombre, @tventa, @costo, @precio, @depto, @precio, @usa, @minimo, @maximo)
            """, ("id", id), ("codigo", codigo), ("nombre", nombre), ("tventa", tipoVenta.ToString()), ("costo", costo), ("precio", precio), ("depto", depto),
            ("minimo", minimo), ("maximo", maximo), ("usa", usaInventario));
        if (existencia is { } hay)
            await EjecutarAsync("INSERT INTO INVENTARIO_BALANCES (PRODUCTO_ID, CANTIDAD_ACTUAL, ALMACEN_ID) VALUES (@id, @c, 1)", ("id", id), ("c", hay));
    }

    /// <summary>
    /// Eleventa abre la caja (docs/migracion-eleventa.md, «Al abrir la caja»): la hora en <c>CAJAS</c>, el renglón del día
    /// en ceros si no existe, el turno con su fondo y su primer ticket abierto. En el piloto el turno lo abre eleventa y la
    /// caja nueva escribe en él (CorteEnElPiloto). Regresa el <c>TURNOS.ID</c>.
    /// </summary>
    public async Task<int> AbrirCajaAsync(int caja, int cajero, DateTime inicio, decimal fondo)
    {
        await EjecutarAsync("UPDATE CAJAS SET ULTIMO_INGRESO = @inicio WHERE ID = @caja", ("inicio", inicio), ("caja", caja));
        if (await ValorAsync("SELECT ID FROM CORTE_OPERACIONES WHERE DIA = @dia AND ID_CAJA = @caja", ("dia", inicio.Date), ("caja", caja)) is null)
            await EjecutarAsync($"INSERT INTO CORTE_OPERACIONES (DIA, ID_CAJA, {string.Join(", ", AcumuladosDelDia)}) VALUES (@dia, @caja, {Ceros(AcumuladosDelDia)})",
                ("dia", inicio.Date), ("caja", caja));
        var dia = Convert.ToInt32(await ValorAsync("SELECT ID FROM CORTE_OPERACIONES WHERE DIA = @dia AND ID_CAJA = @caja", ("dia", inicio.Date), ("caja", caja)));
        await EjecutarAsync($"""
            INSERT INTO TURNOS (ID_CAJA, ID_OPERACION_INICIO, ID_CAJERO, INICIO_EN, DINERO_INICIAL, SOSPECHOSO, {string.Join(", ", AcumuladosDelTurno)})
            VALUES (@caja, @dia, @cajero, @inicio, @fondo, 'F', {Ceros(AcumuladosDelTurno)})
            """, ("caja", caja), ("dia", dia), ("cajero", cajero), ("inicio", inicio), ("fondo", fondo));
        var turno = Convert.ToInt32(await ValorAsync("SELECT ID FROM TURNOS WHERE ID_CAJA = @caja AND TERMINO_EN IS NULL", ("caja", caja)));
        await EjecutarAsync("INSERT INTO VENTATICKETS (CAJA_ID, CAJERO_ID, NOMBRE, CREADO_EN, OPERACION_ID, TURNO_ID) VALUES (@caja, @cajero, 'Ticket 1', @inicio, -1, @turno)",
            ("caja", caja), ("cajero", cajero), ("inicio", inicio), ("turno", turno));
        return turno;
    }

    /// <summary>El corte en eleventa, lo que importa aquí: el turno termina y se borra su ticket abierto.</summary>
    public async Task CortarAsync(int turno, DateTime termino)
    {
        await EjecutarAsync("UPDATE TURNOS SET TERMINO_EN = @termino WHERE ID = @turno", ("termino", termino), ("turno", turno));
        await EjecutarAsync("DELETE FROM VENTATICKETS WHERE TURNO_ID = @turno AND ESTA_ABIERTO = 't'", ("turno", turno));
    }

    /// <summary>Los acumulados que eleventa deja en ceros al abrir un turno (los mismos que el puente, EnvioEleventa).</summary>
    private static readonly string[] AcumuladosDelTurno =
    [
        "ACUMULADO_VENTAS", "ACUMULADO_ENTRADAS", "ACUMULADO_SALIDAS", "ACUMULADO_GANANCIA", "VENTAS_EFECTIVO", "VENTAS_TARJETA",
        "VENTAS_VALES", "VENTAS_CREDITO", "EFECTIVO_AL_CIERRE", "ABONOS_EFECTIVO", "DEVOLUCIONES_VENTAS_EFECTIVO",
        "DEVOLUCIONES_VENTAS_CREDITO", "DEVOLUCIONES_ABONOS_EFECTIVO", "NUMERO_VENTAS", "DEVOLUCIONES_VENTAS_VALES", "ABONOS_TARJETA",
        "ABONOS_VALES", "COMISIONES_TARJETA", "DEVOLUCIONES_VENTAS_TARJETA", "VENTAS_TRANSFERENCIA", "ABONOS_TRANSFERENCIA",
        "VENTAS_CHEQUE", "ABONOS_CHEQUE", "DEVOLUCIONES_VENTAS_TRANS", "DEVOLUCIONES_VENTAS_CHEQUE",
    ];

    /// <summary>Los del día y la caja: los mismos, menos el efectivo al cierre.</summary>
    private static readonly string[] AcumuladosDelDia = [.. AcumuladosDelTurno.Where(c => c != "EFECTIVO_AL_CIERRE")];

    private static string Ceros(string[] columnas) => string.Join(", ", columnas.Select(_ => "0"));

    /// <summary>
    /// Cierra la conexión y borra la base. Antes de borrarla se sueltan las conexiones guardadas de esta base, nunca las de
    /// todas (<c>FbConnection.ClearAllPools</c>), como en las de SQLite (<see cref="ArchivosDePrueba"/>). Hoy ninguna se
    /// guarda (<see cref="ServidorEleventa.Cadena"/> va sin pool), así que no le movía nada a las demás pruebas; esto solo
    /// evita que lo haga si un día se guardan.
    /// <para>
    /// Si otra conexión todavía tiene la base abierta, vuelve a intentarlo cada cuarto de segundo, hasta <see cref="EsperaAlBorrar"/>.
    /// Es la segunda línea: el servicio de prueba ya espera la vuelta de su bandeja antes de detenerse
    /// (<see cref="Servicio.ServicioDePrueba.DisposeAsync"/>), pero otra llamada a Firebird que el servicio dejó de esperar sin cancelarla
    /// (<see cref="FirebirdSinCancelar"/>) puede seguir un momento. Cuando espera, deja una línea en la salida de la prueba; pasado el
    /// límite, deja también su línea y la prueba falla diciendo que la base seguía en uso, para que no se esconda una conexión que
    /// alguien deja abierta. El trabajo «firebird» cuenta esas líneas en la última de su paso «Bitácora de Firebird».
    /// </para>
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await Conexion.DisposeAsync();
        FbConnection.ClearPool(_cadena);
        var desde = Stopwatch.StartNew();
        for (var intento = 1; ; intento++)
        {
            try
            {
                await FbConnection.DropDatabaseAsync(_cadena);
                Vivas.TryRemove(Servidor.Base, out _);
                if (intento > 1)
                    // Con la consola, como el reintento de CrearAsync: el runner la guarda en la salida de la prueba (el .trx).
                    Console.WriteLine($"La base de prueba seguía en uso al borrarla ({Path.GetFileName(Servidor.Base)}); se borró en el " +
                        $"intento {intento}, a los {desde.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s.");
                return;
            }
            catch (FbException e) when (e.Errors.Any(x => x.Number is EsperaDelCandado or BaseEnUso))
            {
                if (desde.Elapsed >= EsperaAlBorrar)
                {
                    Console.WriteLine($"La base de prueba seguía en uso al borrarla ({Path.GetFileName(Servidor.Base)}); se dejó de intentar " +
                        $"en el intento {intento}, a los {desde.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s.");
                    throw new InvalidOperationException(
                        $"La base de prueba {Path.GetFileName(Servidor.Base)} seguía en uso después de " +
                        $"{EsperaAlBorrar.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s y {intento} intentos de borrarla: alguna " +
                        "conexión a ella quedó abierta.", e);
                }
                await Task.Delay(TimeSpan.FromMilliseconds(250));
            }
        }
    }

    private static async Task EjecutarAsync(FbConnection c, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = Comando(c, sql, parametros);
        await comando.ExecuteNonQueryAsync();
    }

    private static FbCommand Comando(FbConnection c, string sql, (string Nombre, object? Valor)[] parametros)
    {
        var comando = new FbCommand(sql, c);
        foreach (var (nombre, valor) in parametros)
            comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        return comando;
    }

    private static readonly string[] Generadores =
    [
        "GEN_VENTATICKETS_ID", "GEN_VENTATICKETS_ARTICULOS_ID", "GEN_INVENTARIO_HISTORIAL_ID", "GEN_TURNOS_ID",
        "GEN_CORTE_OPERACIONES_ID", "GEN_CORTE_VENTAS_POR_DEPTO_ID", "GEN_CORTE_VENTAS_DE_ID", "GEN_DEVOLUCIONES_ID",
        "GEN_DEVOLUCIONES_ARTICULOS_ID", "GEN_CORTE_MOVIMIENTOS_ID", "GEN_INVENTARIO_AJUSTES_ID",
        // Los de un alta de producto (el catálogo único, paso A3).
        "GEN_PRODUCTOS_ID", "GEN_DEPARTAMENTOS_ID", "GEN_INVENTARIO_RECIBOS_ID",
        // El contador de folios de los ajustes: existe, pero eleventa no lo usa (el folio de un ajuste es su ID).
        "INVENTARIO_AJUSTE_FOLIO",
    ];

    private static readonly (string Tabla, string Generador)[] Triggers =
    [
        ("VENTATICKETS", "GEN_VENTATICKETS_ID"), ("VENTATICKETS_ARTICULOS", "GEN_VENTATICKETS_ARTICULOS_ID"),
        ("INVENTARIO_HISTORIAL", "GEN_INVENTARIO_HISTORIAL_ID"), ("TURNOS", "GEN_TURNOS_ID"),
        ("CORTE_OPERACIONES", "GEN_CORTE_OPERACIONES_ID"), ("CORTE_VENTAS_POR_DEPTO", "GEN_CORTE_VENTAS_POR_DEPTO_ID"),
        ("CORTE_VENTAS_DEPTO_OPERACIONES", "GEN_CORTE_VENTAS_DE_ID"), ("DEVOLUCIONES", "GEN_DEVOLUCIONES_ID"),
        ("DEVOLUCIONES_ARTICULOS", "GEN_DEVOLUCIONES_ARTICULOS_ID"), ("CORTE_MOVIMIENTOS", "GEN_CORTE_MOVIMIENTOS_ID"),
        ("INVENTARIO_AJUSTES", "GEN_INVENTARIO_AJUSTES_ID"),
        ("PRODUCTOS", "GEN_PRODUCTOS_ID"), ("DEPARTAMENTOS", "GEN_DEPARTAMENTOS_ID"), ("INVENTARIO_RECIBOS", "GEN_INVENTARIO_RECIBOS_ID"),
    ];

    // Los tipos son los dominios de eleventa: montos y cantidades en FLOAT, acumulados del corte en NUMERIC(18,4).
    private static readonly string[] Esquema =
    [
        "CREATE DOMAIN TLLAVE AS INTEGER",
        "CREATE DOMAIN TCANTIDAD AS FLOAT",
        "CREATE DOMAIN TMONEDA AS FLOAT",
        "CREATE DOMAIN TCURRENCY AS NUMERIC(18, 4)",
        "CREATE DOMAIN TBOOLEANO AS CHAR(1)",
        "CREATE DOMAIN TFECHAHORA AS TIMESTAMP",
        "CREATE DOMAIN TCADENAMEDIANA AS VARCHAR(50)",
        "CREATE DOMAIN TCADENALARGA AS VARCHAR(255)",
        "CREATE DOMAIN TCODIGOPRODUCTO AS VARCHAR(20)",
        "CREATE DOMAIN TNOTA AS BLOB SUB_TYPE 0 SEGMENT SIZE 80",
        "CREATE DOMAIN TFORMAPAGO AS CHAR(10)",
        "CREATE DOMAIN TINTEGER AS INTEGER",
        "CREATE DOMAIN TFOLIO AS INTEGER",
        "CREATE DOMAIN TMONEDA_4_DECIMALES AS INTEGER",
        "CREATE DOMAIN TCODIGOMONEDA AS VARCHAR(3)",
        "CREATE DOMAIN TCANTIDADINV AS DOUBLE PRECISION",
        "CREATE DOMAIN TENUMERADO AS CHAR(1)",
        // Los usuarios, con las columnas de la tienda. La clave (CLAVE) y los permisos (PERMISOS) truenan si alguien los lee: de
        // eleventa solo se traen el número y el nombre (2026-10-25), y ni la importación, ni la lectura, ni el puente, ni la foto
        // de observar-eleventa los leen.
        """
        CREATE TABLE USUARIOS (ID TLLAVE NOT NULL, NOMBRE_COMPLETO TCADENALARGA, DIRECCION TCADENALARGA, TELEFONO TCADENAMEDIANA,
            USUARIO TCADENAMEDIANA NOT NULL, CLAVE COMPUTED BY (CAST(ID / 0 AS VARCHAR(50))), ACTIVO TBOOLEANO,
            PERMISOS COMPUTED BY (CAST(ID / 0 AS VARCHAR(10))), CREATED_ON TFECHAHORA, CORREO TCADENALARGA, ESTA_EN_CAJA_ID TLLAVE,
            ELIMINADO_EN TFECHAHORA, CONSTRAINT PK_USUARIOS PRIMARY KEY (ID))
        """,
        "CREATE TABLE INVENTARIO_APARTADO (PRODUCTO_ID TLLAVE NOT NULL, CANTIDAD_APARTADA TCANTIDAD NOT NULL, TICKET_ID TLLAVE, CAJA_ID TLLAVE)",
        """
        CREATE TABLE DEVOLUCIONES (ID TLLAVE NOT NULL, TURNO_ID TLLAVE, TICKET_ID TLLAVE, TIPO_DEVOLUCION TBOOLEANO, PAGADO_EN TFECHAHORA,
            DEVUELTO_EN TFECHAHORA, CAJERO TCADENAMEDIANA, CAJA TCADENAMEDIANA, TOTAL_DEVUELTO TMONEDA, SINCRONIZADO_EN TFECHAHORA,
            CONSTRAINT PK_DEVOLUCIONES PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE DEVOLUCIONES_ARTICULOS (ID TLLAVE NOT NULL, DEVOLUCION_ID TLLAVE NOT NULL, TICKET_ID TLLAVE, CODIGO_PRODUCTO TCODIGOPRODUCTO,
            DESCRIPCION_PRODUCTO VARCHAR(255), CANTIDAD_DEVUELTA TCANTIDADINV, DINERO_DEVUELTO TMONEDA, INVENTARIO_POST_DEVOLUCION TCANTIDADINV,
            CONSTRAINT PK_DEVOLUCIONES_ARTICULOS PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE CORTE_MOVIMIENTOS (ID TLLAVE NOT NULL, BORRADO_EL TFECHAHORA, CUANDO_FUE TFECHAHORA, MONTO TCURRENCY NOT NULL,
            DESCRIPCION TCADENALARGA NOT NULL, TIPO TCADENAMEDIANA, ID_TURNO TLLAVE, FORMA_PAGO TENUMERADO, RAZON_DEVOLUCION TENUMERADO, ID_CAJA TLLAVE,
            CONSTRAINT PK_CORTE_MOVIMIENTOS PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE CAJAS (ID TLLAVE NOT NULL, NOMBRE TCADENAMEDIANA, ULTIMA_IP TCADENAMEDIANA NOT NULL, ULTIMO_INGRESO TFECHAHORA,
            NOMBRE_PC VARCHAR(255), ELIMINADA_EN TFECHAHORA, ES_PRINCIPAL TBOOLEANO DEFAULT 'F', TERMINAL_ID VARCHAR(40),
            CONSTRAINT PK_CAJAS PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE DEPARTAMENTOS (ID TLLAVE NOT NULL, NOMBRE VARCHAR(255) NOT NULL, PORCENTAJE_IMPUESTO SMALLINT DEFAULT 0,
            ACTIVO TBOOLEANO DEFAULT 1, CONSTRAINT PK_DEPARTAMENTOS PRIMARY KEY (ID))
        """,
        // El mínimo y el máximo de «Productos bajos en inventario» y CHECADO_EN, una fecha sin hora, como en la base de la tienda.
        """
        CREATE TABLE PRODUCTOS (ID TLLAVE NOT NULL, CODIGO TCADENAMEDIANA NOT NULL, DESCRIPCION VARCHAR(255), TVENTA CHAR(1) NOT NULL,
            PCOSTO TMONEDA, PVENTA TMONEDA, DEPT TLLAVE, MAYOREO TMONEDA, DINVENTARIO TCANTIDADINV, DINVMINIMO TCANTIDADINV,
            DINVMAXIMO TCANTIDADINV, CHECADO_EN DATE, MEDIDA_ID TLLAVE, PFINAL TMONEDA DEFAULT 0,
            PMAYOREOFINAL TMONEDA DEFAULT 0, ES_KIT TBOOLEANO DEFAULT 'f', USA_INVENTARIO TBOOLEANO DEFAULT 'f', ELIMINADO_EN TFECHAHORA,
            PROVID TLLAVE, UMEDIDA TLLAVE, IPRIORIDAD SMALLINT, PORCENTAJE_GANANCIA NUMERIC(18, 3) DEFAULT 0, COMPONENTES TCADENALARGA,
            IMPUESTOS TCADENALARGA, PVENTA_ANTERIOR TMONEDA DEFAULT 0, PCOSTO_ANTERIOR TMONEDA DEFAULT 0, PMAYOREO_ANTERIOR TMONEDA DEFAULT 0,
            CONSTRAINT PK_PRODUCTOS PRIMARY KEY (CODIGO))
        """,
        // El recibo de un alta («Alta inicial de producto»), con las columnas de la base de la tienda.
        """
        CREATE TABLE INVENTARIO_RECIBOS (ID TLLAVE NOT NULL, FOLIO TLLAVE NOT NULL, RECIBIDO_EN TFECHAHORA NOT NULL, ORDEN_DE_COMPRA_ID TLLAVE,
            CAJA_ID TLLAVE, USUARIO_ID TLLAVE, ALMACEN_ID TLLAVE, PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE INVENTARIO_RECIBOS_DETALLE (INVENTARIO_RECIBO_ID TLLAVE NOT NULL, SECUENCIA TLLAVE NOT NULL, PRODUCTO_ID TLLAVE NOT NULL,
            CANTIDAD_RECIBIDA TCANTIDAD NOT NULL, COSTO_UNITARIO TMONEDA NOT NULL)
        """,
        "CREATE TABLE INVENTARIO_BALANCES (PRODUCTO_ID TLLAVE NOT NULL, CANTIDAD_ACTUAL TCANTIDAD, ALMACEN_ID TLLAVE, UNIQUE (PRODUCTO_ID))",
        // De las promociones por cantidad, solo lo que lee la lectura de cada pocos minutos (LectorEleventa).
        """
        CREATE TABLE PROMOCIONES_POR_CANTIDAD (ID TLLAVE NOT NULL, PRODUCTO_CODIGO TCODIGOPRODUCTO NOT NULL, DESDE TCANTIDAD,
            PRECIO_PROMOCION_CON_IMPUESTOS TMONEDA, CONSTRAINT PK_PROMOCIONES_POR_CANTIDAD PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE INVENTARIO_HISTORIAL (ID TLLAVE NOT NULL, PRODUCTO_ID TLLAVE NOT NULL, CUANDO_FUE TFECHAHORA NOT NULL,
            CANTIDAD_ANTERIOR TCANTIDAD NOT NULL, CANTIDAD TCANTIDAD NOT NULL, DESCRIPCION TCADENALARGA, COSTO_UNITARIO TMONEDA,
            COSTO_DESPUES TMONEDA, AJUSTE_ID TLLAVE, RECIBO_INVENTARIO_ID TLLAVE, VENTA_ID TLLAVE, TRANSFERENCIA_ID TLLAVE, CAJA_ID TLLAVE,
            VENTA_POR_KIT TBOOLEANO, USUARIO_ID TLLAVE, ALMACEN_ID TLLAVE, PRIMARY KEY (ID))
        """,
        // Los ajustes de inventario (Inventario › Ajustes), con las columnas y los tipos de la base de la tienda.
        """
        CREATE TABLE INVENTARIO_AJUSTES (ID TLLAVE NOT NULL, FOLIO TLLAVE NOT NULL, CUANDO_FUE TFECHAHORA NOT NULL, PRODUCTO_ID TLLAVE NOT NULL,
            CANTIDAD TCANTIDAD NOT NULL, COSTO_UNITARIO TMONEDA NOT NULL, DESCRIPCION TCADENALARGA NOT NULL, MOTIVO TCADENALARGA NOT NULL,
            CAJA_ID TLLAVE, USUARIO_ID TLLAVE, ALMACEN_ID TLLAVE, PRIMARY KEY (ID))
        """,
        "CREATE INDEX IDX_INV_HIST_PROD ON INVENTARIO_HISTORIAL (PRODUCTO_ID, CUANDO_FUE)",
        """
        CREATE TABLE VENTATICKETS (ID TLLAVE NOT NULL, FOLIO TFOLIO, CAJA_ID TLLAVE NOT NULL, CAJERO_ID TLLAVE NOT NULL,
            NOMBRE TCADENAMEDIANA, CREADO_EN TFECHAHORA, SUBTOTAL TMONEDA DEFAULT 0, IMPUESTOS TMONEDA DEFAULT 0, TOTAL TMONEDA DEFAULT 0,
            GANANCIA TMONEDA DEFAULT 0, ESTA_ABIERTO TBOOLEANO DEFAULT 't', CLIENTE_ID TLLAVE, VENDIDO_EN TFECHAHORA,
            ES_MODIFICABLE TBOOLEANO DEFAULT 't', PAGO_CON TMONEDA, MONEDA TCODIGOMONEDA, NUMERO_ARTICULOS TINTEGER DEFAULT 0,
            PAGADO_EN TFECHAHORA, ESTA_CANCELADO TBOOLEANO DEFAULT 'f', OPERACION_ID TLLAVE NOT NULL, OLD_TICKET_ID TLLAVE, NOTAS TNOTA,
            IMPRIMIR_NOTA TBOOLEANO DEFAULT 't', FORMA_PAGO TFORMAPAGO, REFERENCIA TCADENALARGA, FACTURA_ID TLLAVE,
            TOTAL_DEVUELTO TMONEDA DEFAULT 0, TOTAL_AHORRADO TMONEDA DEFAULT 0 NOT NULL, TURNO_ID TLLAVE, TIPO_DE_CAMBIO TMONEDA DEFAULT 1,
            TOTAL_CREDITO TMONEDA DEFAULT 0, NOTAS_AL_PIE TNOTA DEFAULT NULL, REFRESCAR_TICKET TBOOLEANO DEFAULT 'F',
            TOTAL_FACTURABLE TMONEDA DEFAULT 0 NOT NULL, CLIENTESV2_ID INTEGER DEFAULT 1 NOT NULL, CLIENTESV2_CREDITO_ID INTEGER,
            ACTIVO CHAR(1) DEFAULT 't', IMPRIMIR_DATOS_CLIENTE CHAR(1), SALDO_CREDITO TMONEDA DEFAULT 0 NOT NULL,
            IMPUESTOS_RETENIDOS TMONEDA DEFAULT 0 NOT NULL, CONSTRAINT PK_VENTATICKETS PRIMARY KEY (ID))
        """,
        "CREATE DESCENDING INDEX IX_FOLIO ON VENTATICKETS (FOLIO)",
        """
        CREATE TABLE VENTATICKETS_ARTICULOS (ID TLLAVE NOT NULL, TICKET_ID TLLAVE NOT NULL, PRODUCTO_CODIGO TCODIGOPRODUCTO NOT NULL,
            PRODUCTO_NOMBRE TCADENALARGA NOT NULL, CANTIDAD TCANTIDAD NOT NULL, GANANCIA TMONEDA, DEPARTAMENTO_ID TLLAVE,
            PAGADO_EN TFECHAHORA, USA_MAYOREO TBOOLEANO DEFAULT 'f', PORCENTAJE_DESCUENTO TCANTIDAD, COMPONENTES TCADENALARGA,
            IMPUESTOS_USADOS TCADENALARGA, IMPUESTO_UNITARIO TMONEDA, PRECIO_USADO TMONEDA, CANTIDAD_DEVUELTA TCANTIDAD DEFAULT 0,
            FUE_DEVUELTO TBOOLEANO DEFAULT 'f', PORCENTAJE_PAGADO TMONEDA_4_DECIMALES DEFAULT 0, PRECIO_FINAL TMONEDA DEFAULT 0,
            AGREGADO_EN TFECHAHORA, TOTAL_ARTICULO TMONEDA DEFAULT NULL, CONSTRAINT PK_VENTATICKETS_ARTICULOS PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE CORTE_OPERACIONES (ID TLLAVE NOT NULL, DIA TFECHAHORA NOT NULL, ID_CAJA TLLAVE, ACUMULADO_VENTAS TCURRENCY,
            ACUMULADO_ENTRADAS TCURRENCY, ACUMULADO_SALIDAS TCURRENCY, ACUMULADO_GANANCIA TCURRENCY, VENTAS_EFECTIVO TCURRENCY,
            VENTAS_TARJETA TCURRENCY, VENTAS_VALES TCURRENCY, VENTAS_CREDITO TCURRENCY, ABONOS_EFECTIVO TCURRENCY,
            DEVOLUCIONES_VENTAS_EFECTIVO TCURRENCY, DEVOLUCIONES_VENTAS_CREDITO TCURRENCY, DEVOLUCIONES_ABONOS_EFECTIVO TCURRENCY,
            NUMERO_VENTAS TINTEGER DEFAULT 0, DEVOLUCIONES_VENTAS_VALES TCURRENCY, ABONOS_TARJETA TCURRENCY DEFAULT 0,
            ABONOS_VALES TCURRENCY DEFAULT 0, COMISIONES_TARJETA TMONEDA DEFAULT 0,
            DEVOLUCIONES_VENTAS_TARJETA NUMERIC(10, 4) DEFAULT 0.0000 NOT NULL, VENTAS_TRANSFERENCIA NUMERIC(18, 4) DEFAULT 0,
            ABONOS_TRANSFERENCIA NUMERIC(18, 4) DEFAULT 0, VENTAS_CHEQUE NUMERIC(18, 4) DEFAULT 0, ABONOS_CHEQUE NUMERIC(18, 4) DEFAULT 0,
            DEVOLUCIONES_VENTAS_TRANS NUMERIC(18, 4) DEFAULT 0, DEVOLUCIONES_VENTAS_CHEQUE NUMERIC(18, 4) DEFAULT 0,
            CONSTRAINT PK_CORTE_OPERACIONES PRIMARY KEY (ID), CONSTRAINT UNQ1_CORTE_OPERACIONES UNIQUE (DIA, ID_CAJA))
        """,
        """
        CREATE TABLE TURNOS (ID TLLAVE NOT NULL, ID_CAJA TLLAVE NOT NULL, ID_OPERACION_INICIO TLLAVE NOT NULL, ID_OPERACION_FIN TLLAVE,
            ID_CAJERO TLLAVE, INICIO_EN TFECHAHORA NOT NULL, TERMINO_EN TFECHAHORA, DINERO_INICIAL TCURRENCY NOT NULL,
            SOSPECHOSO CHAR(1) NOT NULL, ACUMULADO_VENTAS TCURRENCY NOT NULL, ACUMULADO_ENTRADAS TCURRENCY,
            ACUMULADO_SALIDAS TCURRENCY DEFAULT 0, ACUMULADO_GANANCIA TCURRENCY, VENTAS_EFECTIVO TCURRENCY, VENTAS_TARJETA TCURRENCY,
            VENTAS_VALES TCURRENCY, VENTAS_CREDITO TCURRENCY, EFECTIVO_AL_CIERRE TCURRENCY, ABONOS_EFECTIVO TCURRENCY,
            DEVOLUCIONES_VENTAS_EFECTIVO TCURRENCY, DEVOLUCIONES_VENTAS_CREDITO TCURRENCY, DEVOLUCIONES_ABONOS_EFECTIVO TCURRENCY,
            NUMERO_VENTAS TINTEGER, DEVOLUCIONES_VENTAS_VALES TCURRENCY, ABONOS_TARJETA TCURRENCY DEFAULT 0, ABONOS_VALES TCURRENCY DEFAULT 0,
            COMISIONES_TARJETA TMONEDA DEFAULT 0, SINCRONIZADO_EN TFECHAHORA, DEVOLUCIONES_VENTAS_TARJETA NUMERIC(10, 4) DEFAULT 0.0000 NOT NULL,
            VENTAS_TRANSFERENCIA NUMERIC(18, 4) DEFAULT 0, ABONOS_TRANSFERENCIA NUMERIC(18, 4) DEFAULT 0, VENTAS_CHEQUE NUMERIC(18, 4) DEFAULT 0,
            ABONOS_CHEQUE NUMERIC(18, 4) DEFAULT 0, DEVOLUCIONES_VENTAS_TRANS NUMERIC(18, 4) DEFAULT 0,
            DEVOLUCIONES_VENTAS_CHEQUE NUMERIC(18, 4) DEFAULT 0,
            CONSTRAINT PK_TURNOS PRIMARY KEY (ID), CONSTRAINT UNQ_TURNO_ABIERTO_CAJA UNIQUE (ID_CAJA, TERMINO_EN))
        """,
        """
        CREATE TABLE CORTE_VENTAS_POR_DEPTO (ID TLLAVE NOT NULL, ID_DEPARTAMENTO TLLAVE, ACUMULADO_VENTAS TMONEDA, ID_TURNO TLLAVE,
            ACUMULADO_GANANCIAS TCURRENCY DEFAULT 0, CONSTRAINT PK_CORTE_VENTAS_POR_DEPTO PRIMARY KEY (ID))
        """,
        """
        CREATE TABLE CORTE_VENTAS_DEPTO_OPERACIONES (ID TLLAVE NOT NULL, ID_DEPARTAMENTO TLLAVE, ACUMULADO_VENTAS TMONEDA, ID_OPERACION TLLAVE,
            ACUMULADO_GANANCIAS TCURRENCY DEFAULT 0, CONSTRAINT PK_CORTE_VENTAS_DEPTO_OPERACION PRIMARY KEY (ID))
        """,
        // La versión de la base (SCHEMA_INFO.VERSION_DB), como en la tienda.
        "CREATE TABLE SCHEMA_INFO (VERSION_DB INTEGER)",
        .. Generadores.Select(g => $"CREATE GENERATOR {g}"),
        .. Triggers.Select(t => $"""
            CREATE TRIGGER {t.Generador[4..^3]}_BI FOR {t.Tabla} ACTIVE BEFORE INSERT POSITION 0
            AS BEGIN IF (NEW.ID IS NULL) THEN NEW.ID = GEN_ID({t.Generador}, 1); END
            """),
    ];
}
