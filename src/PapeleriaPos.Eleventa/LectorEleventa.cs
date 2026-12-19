using System.Data.Common;
using System.Diagnostics;
using System.Text;
using System.Net.Sockets;
using FirebirdSql.Data.FirebirdClient;
using FirebirdSql.Data.Services;
using PapeleriaPos.Datos;

namespace PapeleriaPos.Eleventa;

/// <summary>Dónde están las dos versiones de Firebird 2.5 que hacen falta (ver docs/migracion-eleventa.md).</summary>
/// <param name="Carpeta32">Firebird 2.5 embebido de 32 bits con gbak.exe y fbembed.dll copiado como fbclient.dll.</param>
/// <param name="Carpeta64">Firebird 2.5 embebido de 64 bits (fbembed.dll).</param>
public sealed record FirebirdLocal(string Carpeta32, string Carpeta64)
{
    public string Gbak32 => Path.Combine(Carpeta32, "gbak.exe");
    public string Embebido64 => Path.Combine(Carpeta64, "fbembed.dll");

    public void Verificar()
    {
        foreach (var archivo in new[] { Gbak32, Path.Combine(Carpeta32, "fbclient.dll"), Embebido64 })
        {
            if (!File.Exists(archivo))
                throw new FileNotFoundException($"Falta {archivo}. Ver «Leer la base» en docs/migracion-eleventa.md.", archivo);
        }
    }
}

/// <summary>
/// El Firebird de la caja principal de eleventa (el que abren sus cajas por la red). La base es la ruta en esa PC
/// («C:\…\PDVDATA.FDB»). Los datos reales van en la configuración de la caja, nunca en el repositorio.
/// </summary>
public sealed record ServidorEleventa(string Servidor, string Base, string Usuario, string Clave, int Puerto = 3050)
{
    // WIN1252 no viene en .NET: sin esto, Firebird no abre la conexión («Invalid character set specified»).
    static ServidorEleventa() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public string Cadena() => new FbConnectionStringBuilder
    {
        DataSource = Servidor,
        Port = Puerto,
        Database = Base,
        UserID = Usuario,
        Password = Clave,
        // Como la copia: charset NONE con texto en Windows-1252.
        Charset = "WIN1252",
        Pooling = false,
        ConnectionTimeout = 10,
        // Firebird 2.0 no cifra la conexión.
        WireCrypt = FbWireCrypt.Disabled,
    }.ToString();

    public override string ToString() => $"{Servidor}:{Puerto}/{Base}";

    /// <summary>
    /// De qué base es, en un solo lugar (el <c>.origen</c> de los respaldos se escribe y se compara con esto; segunda revisión del
    /// PR #145): la PC, el puerto y la ruta como la abre Windows, sin los espacios ni los puntos del final del nombre (Windows los
    /// quita: «PDVDATA.FDB » es la misma base) ni los espacios alrededor. Se compara sin importar mayúsculas, como Windows.
    /// </summary>
    public string Identidad => $"{Servidor.Trim()}:{Puerto}/{RutaDeLaBase}";

    /// <summary>La ruta del archivo, sin lo que Windows ignora al final: otra IP u otro puerto es la misma base; otra ruta, otra (el ensayo).</summary>
    public string RutaDeLaBase => RutaDe(Base);

    /// <inheritdoc cref="RutaDeLaBase"/>
    public static string RutaDe(string @base) => @base.Trim().TrimEnd('.', ' ');

    /// <summary>Si una identidad guardada (la de un <c>.origen</c>) es la de esta base.</summary>
    public bool EsLaMismaBase(string identidad) => string.Equals(identidad.Trim(), Identidad, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// El nombre del archivo de la base, para nombrar sus respaldos: «PDVDATA», «PDVDATA-ENSAYO». Solo letras, números, «-» y «_».
    /// </summary>
    public string NombreDeLaBase
    {
        get
        {
            var ruta = Base.Trim().TrimEnd('.', ' ');
            var nombre = ruta[(ruta.LastIndexOfAny(['\\', '/', ':']) + 1)..];
            if (nombre.LastIndexOf('.') is > 0 and var punto)
                nombre = nombre[..punto];
            var limpio = new string(nombre.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');
            return limpio.Length > 0 ? limpio : "base";
        }
    }
}

/// <summary>
/// Las llamadas del puente a Firebird nunca llevan con qué cancelarlas (revisión del 2026-10-17). Con el Firebird de la
/// tienda (2.0.1, protocolo 10), FirebirdClient no sabe cancelar una llamada: si se le pide (al vencer un límite o al
/// apagar el servicio), lanza el error desde un temporizador, fuera de todo <c>try</c>, y truena el proceso del servicio.
/// Por eso se dejan de esperar con <c>WaitAsync</c> y siguen solas por detrás: lo que alcancen a guardar lo encuentra la
/// marca en el siguiente intento, y la revisión del folio solo lo mueve si todavía tiene el que se revisó.
/// </summary>
public static class FirebirdSinCancelar
{
    public static CancellationToken Nunca => CancellationToken.None;
}

/// <summary>
/// Lee la base de eleventa. Nunca abre el archivo original: lo copia a una carpeta de trabajo, lo respalda con el
/// gbak de 32 bits (la base es de Firebird 1.5 de 32 bits y el Firebird de 64 bits no la abre) y restaura el respaldo
/// como base de 64 bits, que es la que se lee.
/// </summary>
public static class LectorEleventa
{
    static LectorEleventa() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static async Task<DatosEleventa> LeerAsync(string fdb, FirebirdLocal firebird, Action<string> avance, CancellationToken ct = default)
    {
        firebird.Verificar();
        var trabajo = Directory.CreateTempSubdirectory("papeleria-pos-eleventa-");
        try
        {
            avance("Copiando la base…");
            var copia = Path.Combine(trabajo.FullName, "copia.fdb");
            File.Copy(fdb, copia);

            avance("Respaldando con Firebird de 32 bits…");
            var respaldo = Path.Combine(trabajo.FullName, "respaldo.fbk");
            await RespaldarAsync(firebird, copia, respaldo, ct);

            avance("Restaurando como base de 64 bits…");
            var base64 = Path.Combine(trabajo.FullName, "eleventa64.fdb");
            Restaurar(firebird, respaldo, base64);

            avance("Leyendo datos…");
            await using var conexion = new FbConnection(Cadena(firebird, base64));
            await conexion.OpenAsync(ct);
            return await LeerAsync(conexion, ct);
        }
        finally
        {
            FbConnection.ClearAllPools();
            try
            {
                trabajo.Delete(recursive: true);
            }
            catch (IOException)
            {
                avance($"No se pudo borrar la carpeta de trabajo {trabajo.FullName}; se puede borrar a mano.");
            }
        }
    }

    private static string Cadena(FirebirdLocal firebird, string fdb, bool conClave = false) => new FbConnectionStringBuilder
    {
        ServerType = FbServerType.Embedded,
        Database = fdb,
        ClientLibrary = firebird.Embebido64,
        UserID = "SYSDBA",
        // El modo embebido no revisa credenciales, pero la API de servicios (restaurar) exige el campo.
        Password = conClave ? "embebido" : null,
        // La base es charset NONE con texto en Windows-1252 (la ñ es el byte F1).
        Charset = "WIN1252",
        Pooling = false,
    }.ToString();

    private static async Task RespaldarAsync(FirebirdLocal firebird, string fdb, string fbk, CancellationToken ct)
    {
        var inicio = new ProcessStartInfo(firebird.Gbak32)
        {
            WorkingDirectory = firebird.Carpeta32,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argumento in new[] { "-b", "-g", "-user", "SYSDBA", fdb, fbk })
            inicio.ArgumentList.Add(argumento);

        using var gbak = Process.Start(inicio)!;
        var salida = gbak.StandardOutput.ReadToEndAsync(ct);
        var errores = gbak.StandardError.ReadToEndAsync(ct);
        await gbak.WaitForExitAsync(ct);
        if (gbak.ExitCode != 0 || !File.Exists(fbk))
            throw new InvalidOperationException($"gbak no pudo respaldar la base (código {gbak.ExitCode}):\n{await errores}{await salida}");
    }

    private static void Restaurar(FirebirdLocal firebird, string fbk, string fdb)
    {
        // Con Verbose el cliente lee la salida del servicio hasta el final; sin él, Execute regresa antes de terminar.
        var restaurar = new FbRestore(Cadena(firebird, fdb, conClave: true)) { PageSize = 16384, Options = FbRestoreFlags.Create, Verbose = true };
        restaurar.BackupFiles.Add(new FbBackupFile(fbk));
        var errores = new List<string>();
        restaurar.ServiceOutput += (_, e) =>
        {
            if (e.Message.Replace(" ", "").StartsWith("gbak:ERROR", StringComparison.OrdinalIgnoreCase))
                errores.Add(e.Message);
        };
        restaurar.Execute();
        if (errores.Count > 0 || !File.Exists(fdb))
            throw new InvalidOperationException($"No se pudo restaurar el respaldo de eleventa:\n{string.Join('\n', errores)}");
    }

    /// <summary>
    /// Todo lo que se importa, de una copia de eleventa en un Firebird (<c>importar-eleventa --servidor</c>, revisión del PR #144): en
    /// la tienda, la copia del ensayo en el Firebird de la caja principal, leída por la red desde la caja 2. Como lo de
    /// <see cref="LeerAsync(FbConnection, CancellationToken)"/>, solo leyendo.
    /// </summary>
    public static async Task<DatosEleventa> LeerAsync(ServidorEleventa servidor, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await LeerAsync(conexion, ct);
    }

    /// <summary>
    /// Que una ruta de <c>importar-eleventa --servidor</c> es la base en uso de eleventa (<c>PDVDATA.FDB</c>, o su alias
    /// <c>PDVDATA</c>), no una copia: la importación lee todo el historial, y eso se lee de una copia con otro nombre
    /// (<c>PDVDATA-ENSAYO.FDB</c>, docs/pruebas-en-tienda.md), nunca de la base con la que vende la tienda (revisión del PR #144,
    /// decidido, por revisar).
    /// </summary>
    public static bool EsLaBaseEnUso(string ruta)
    {
        var archivo = ruta.Trim().Split('\\', '/').Last().Trim();
        return archivo.Equals("PDVDATA.FDB", StringComparison.OrdinalIgnoreCase) || archivo.Equals("PDVDATA", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Todo lo que se importa: el catálogo y el historial (los tickets con sus líneas y las devoluciones), todo de una sola
    /// foto: una transacción de solo lectura y con foto fija (antes el catálogo y el historial iban en dos). La marca de cada
    /// ticket (<c>CREADO_EN</c>) y las devoluciones son para la importación final: con ellas se reconoce lo que escribió el puente.
    /// </summary>
    public static async Task<DatosEleventa> LeerAsync(FbConnection c, CancellationToken ct = default)
    {
        await using var tx = await SoloLecturaAsync(c, ct);
        var datos = await CatalogoAsync(c, tx, null, null, ct);
        var leidos = new DatosEleventa
        {
            Departamentos = datos.Departamentos,
            Productos = datos.Productos,
            Existencias = datos.Existencias,
            Promociones = datos.Promociones,
            Usuarios = datos.Usuarios,
            Tickets = await Leer(c, tx, "SELECT ID, FOLIO, VENDIDO_EN, TOTAL, ESTA_CANCELADO, CREADO_EN FROM VENTATICKETS",
                r => new FilaTicket(Entero(r, 0), EnteroONulo(r, 1), r.IsDBNull(2) ? null : r.GetDateTime(2), Doble(r, 3),
                    Texto(r, 4) is "t" or "T", r.IsDBNull(5) ? null : r.GetDateTime(5)), ct),
            Lineas = await Leer(c, tx, ColumnasDeLasLineas, Linea, ct),
            Devoluciones = await Leer(c, tx, """
                SELECT ID, TICKET_ID, TIPO_DEVOLUCION, DEVUELTO_EN, TOTAL_DEVUELTO, CAJERO, CAJA, TURNO_ID FROM DEVOLUCIONES
                WHERE TICKET_ID IS NOT NULL AND DEVUELTO_EN IS NOT NULL
                """,
                r => new DevolucionLeida(Entero(r, 0), Entero(r, 1), Texto(r, 2) is "C" or "c", r.GetDateTime(3),
                    r.IsDBNull(4) ? 0 : (decimal)Convert.ToSingle(r.GetValue(4)), Texto(r, 5), Texto(r, 6), EnteroONulo(r, 7), []), ct),
        };
        await tx.CommitAsync(ct);
        return leidos;
    }

    // Las líneas viejas no traen TOTAL_ARTICULO ni PRECIO_FINAL: su precio está en PRECIO_USADO.
    private const string ColumnasDeLasLineas = """
        SELECT TICKET_ID, PRODUCTO_CODIGO, PRODUCTO_NOMBRE, CANTIDAD, TOTAL_ARTICULO, PRECIO_FINAL, GANANCIA, DEPARTAMENTO_ID, USA_MAYOREO,
            PRECIO_USADO
        FROM VENTATICKETS_ARTICULOS
        """;

    private static FilaLinea Linea(DbDataReader r) =>
        new(Entero(r, 0), Texto(r, 1), Texto(r, 2), Doble(r, 3), DobleONulo(r, 4), DobleONulo(r, 5), Doble(r, 6), EnteroONulo(r, 7),
            Texto(r, 8) is "t" or "T", DobleONulo(r, 9));

    /// <summary>
    /// El eleventa de la caja principal, por la red, como lo abre una caja de eleventa: solo para leer el catálogo cada
    /// pocos minutos (docs/migracion-eleventa.md, «El piloto»). No escribe nada.
    /// </summary>
    public static async Task<DatosEleventa> LeerCatalogoAsync(ServidorEleventa servidor, CancellationToken ct = default) =>
        await LeerCatalogoAsync(servidor, null, ct);

    /// <param name="piloto">Lo del piloto que se lee en la misma foto (los turnos de la caja 2); vacío fuera del piloto.</param>
    public static Task<DatosEleventa> LeerCatalogoAsync(ServidorEleventa servidor, ConsultaDelPiloto? piloto, CancellationToken ct = default) =>
        LeerCatalogoAsync(servidor, piloto, null, ct);

    /// <param name="historial">Lo cobrado en eleventa que va al historial, en la misma foto; vacío si no se pide.</param>
    public static async Task<DatosEleventa> LeerCatalogoAsync(ServidorEleventa servidor, ConsultaDelPiloto? piloto, ConsultaDelHistorial? historial,
        CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        return await LeerCatalogoAsync(conexion, piloto, historial, ct);
    }

    public static Task<DatosEleventa> LeerCatalogoAsync(FbConnection c, CancellationToken ct = default) => LeerCatalogoAsync(c, null, ct);

    /// <summary>
    /// Los usuarios de eleventa (2026-10-25): su número, su usuario, su nombre y si siguen activos. Nunca <c>CLAVE</c> (su clave)
    /// ni <c>PERMISOS</c>: de eleventa solo se traen el número y el nombre; el PIN y los permisos son del POS.
    /// </summary>
    public const string ConsultaUsuarios = "SELECT ID, USUARIO, NOMBRE_COMPLETO, ACTIVO, ELIMINADO_EN FROM USUARIOS";

    /// <summary>
    /// Lo que cambia durante el día y hace falta para vender: departamentos, productos (con precios, costo y su mínimo y
    /// máximo de inventario), existencias, promociones y los usuarios (<see cref="ConsultaUsuarios"/>); sin las ventas, que
    /// pesan y no hacen falta cada pocos minutos. En una transacción de solo lectura y con foto fija: todo es del mismo
    /// momento, y eleventa ni lo nota. En el piloto, en la misma foto, lo que el puente necesita saber
    /// (<see cref="ConsultaDelPiloto"/>).
    /// </summary>
    public static Task<DatosEleventa> LeerCatalogoAsync(FbConnection c, ConsultaDelPiloto? piloto, CancellationToken ct = default) =>
        LeerCatalogoAsync(c, piloto, null, ct);

    /// <param name="historial">
    /// Lo cobrado en eleventa que va al historial (<see cref="ConsultaDelHistorial"/>), en la misma foto: así lo vendido con un producto
    /// que se dio de alta allá ya lo encuentra la lectura del catálogo, y lo que escribió el puente se ve con su marca.
    /// </param>
    public static async Task<DatosEleventa> LeerCatalogoAsync(FbConnection c, ConsultaDelPiloto? piloto, ConsultaDelHistorial? historial,
        CancellationToken ct = default)
    {
        await using var tx = await SoloLecturaAsync(c, ct);
        var datos = await CatalogoAsync(c, tx, piloto, historial, ct);
        await tx.CommitAsync(ct);
        return datos;
    }

    /// <summary>Una transacción de solo lectura y con foto fija: todo lo que se lee en ella es del mismo momento, y no escribe nada.</summary>
    private static async Task<FbTransaction> SoloLecturaAsync(FbConnection c, CancellationToken ct) =>
        await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);

    private static async Task<DatosEleventa> CatalogoAsync(FbConnection c, FbTransaction tx, ConsultaDelPiloto? piloto, ConsultaDelHistorial? historial,
        CancellationToken ct) =>
        new()
        {
            Piloto = piloto is null ? null : await LeerDelPilotoAsync(c, tx, piloto, ct),
            Historial = historial is null ? null : await LeerDelHistorialAsync(c, tx, historial, ct),
            // ACTIVO vacío es activo (eleventa lo pone en «1» por omisión), como lo lee el puente (EnvioEleventa.Catalogo).
            Departamentos = await Leer(c, tx, "SELECT ID, NOMBRE, ACTIVO FROM DEPARTAMENTOS",
                r => new FilaDepartamento(Entero(r, 0), Texto(r, 1), r.IsDBNull(2) || Texto(r, 2) is "1" or "t" or "T"), ct),
            // Todo el catálogo cada vez, y se compara: un cambio solo del mínimo también llega (eleventa no anota cuándo cambió un
            // producto; CHECADO_EN es una fecha sin hora).
            Productos = await Leer(c, tx,
                "SELECT ID, CODIGO, DESCRIPCION, TVENTA, MEDIDA_ID, PCOSTO, PFINAL, PMAYOREOFINAL, DEPT, ELIMINADO_EN, DINVMINIMO, DINVMAXIMO FROM PRODUCTOS",
                r => new FilaProducto(Entero(r, 0), Texto(r, 1), Texto(r, 2), Texto(r, 3) is { Length: > 0 } tv ? tv[0] : 'U',
                    EnteroONulo(r, 4), Doble(r, 5), Doble(r, 6), Doble(r, 7), EnteroONulo(r, 8), !r.IsDBNull(9), Doble(r, 10), Doble(r, 11)), ct),
            Existencias = await Leer(c, tx, "SELECT PRODUCTO_ID, CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES",
                r => new FilaExistencia(Entero(r, 0), Doble(r, 1)), ct),
            Promociones = await Leer(c, tx, "SELECT PRODUCTO_CODIGO, DESDE, PRECIO_PROMOCION_CON_IMPUESTOS FROM PROMOCIONES_POR_CANTIDAD",
                r => new FilaPromocion(Texto(r, 0), Doble(r, 1), Doble(r, 2)), ct),
            Usuarios = await Leer(c, tx, ConsultaUsuarios,
                r => new FilaUsuario(Entero(r, 0), Texto(r, 1), Texto(r, 2), Texto(r, 3) is not ("0" or "f" or "F" or "n" or "N"), !r.IsDBNull(4)), ct),
            UltimoFolio = (await Leer(c, tx, "SELECT MAX(FOLIO) FROM VENTATICKETS", r => r.IsDBNull(0) ? (int?)null : Entero(r, 0), ct)).FirstOrDefault(),
            // Si eleventa se actualizó a una versión en la que el puente no se probó, no se le escribe (auditoría 2, A11-54); la lectura sigue.
            VersionDeLaBase = await VersionDeEleventa.LeerAsync(c, tx, ct),
            HoraDelServidor = (await Leer(c, tx, "SELECT CURRENT_TIMESTAMP FROM RDB$DATABASE", r => (DateTime?)r.GetDateTime(0), ct)).FirstOrDefault(),
        };

    /// <summary>
    /// Lo del piloto: los turnos abiertos de la caja 2 y los que adoptó la caja nueva (si eleventa ya los cerró, con lo que
    /// se contó y lo que faltó o sobró al cerrar), las devoluciones de los tickets que mandó la caja 2 y si sigue ahí lo
    /// que escribió el puente. Solo lee.
    /// </summary>
    private static async Task<DatosDelPiloto> LeerDelPilotoAsync(FbConnection c, FbTransaction tx, ConsultaDelPiloto consulta, CancellationToken ct)
    {
        static FilaTurno Turno(DbDataReader r) => new(Entero(r, 0), Entero(r, 1), r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetDateTime(3),
            r.IsDBNull(4) ? null : Convert.ToDecimal(r.GetValue(4), System.Globalization.CultureInfo.InvariantCulture));
        const string columnas = "SELECT ID, ID_CAJA, INICIO_EN, TERMINO_EN, EFECTIVO_AL_CIERRE FROM TURNOS";

        var turnos = await Leer(c, tx, $"{columnas} WHERE ID_CAJA IN ({string.Join(",", consulta.Cajas.DefaultIfEmpty(0))}) AND TERMINO_EN IS NULL", Turno, ct);
        foreach (var grupo in ListasIn.Grupos(consulta.Turnos))
            turnos.AddRange((await Leer(c, tx, $"{columnas} WHERE ID IN ({grupo})", Turno, ct)).Where(t => turnos.All(x => x.Id != t.Id)));

        // Eleventa anota lo que faltó o sobró al cerrar como una salida o entrada del corte: «Efectivo faltante al cerrar
        // turno de…» (docs/migracion-eleventa.md, «Cancelar, devolver y cerrar el turno»).
        var cierres = new List<FilaCierreDeTurno>();
        foreach (var grupo in ListasIn.Grupos(turnos.Where(t => t.Termino is not null).Select(t => t.Id)))
            cierres.AddRange(await Leer(c, tx, $"""
                SELECT ID_TURNO, TIPO, MONTO FROM CORTE_MOVIMIENTOS
                WHERE ID_TURNO IN ({grupo}) AND (DESCRIPCION STARTING WITH 'Efectivo faltante al cerrar turno'
                    OR DESCRIPCION STARTING WITH 'Efectivo sobrante al cerrar turno')
                """,
                r => new FilaCierreDeTurno(Entero(r, 0), Texto(r, 1) == "Salida", Convert.ToDecimal(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture)), ct));
        // La vuelta: lo que se devolvió o canceló en eleventa de los tickets que mandó la caja 2. También, por su fecha, lo devuelto a cualquier
        // ticket de sus cajas de eleventa: la de un ticket del POS de más días también llega (auditoría 2, A11-04; la vuelta deja lo que no es suyo).
        var tickets = new HashSet<int>(consulta.Tickets ?? []);
        if (consulta.DevolucionesDesde is { } desde && consulta.Cajas.Count > 0)
            tickets.UnionWith(await Leer(c, tx, $"""
                SELECT DISTINCT D.TICKET_ID FROM DEVOLUCIONES D JOIN VENTATICKETS T ON T.ID = D.TICKET_ID
                WHERE D.DEVUELTO_EN >= CAST('{desde.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}' AS TIMESTAMP)
                    AND T.CAJA_ID IN ({string.Join(",", consulta.Cajas)})
                """, r => Entero(r, 0), ct));
        var devoluciones = tickets.Count > 0 ? await TicketsDeEleventa.DevolucionesAsync(c, tx, tickets, ct) : [];
        // Lo contado en eleventa mientras aquí había algo sin llegar allá: al llegar se cuenta dos veces (auditoría 2, A11-55). Solo la tabla de
        // los ajustes, que es corta (no el kardex). Un recibo (F4) suma lo recibido: no se cuenta dos veces con lo de aquí.
        var ajustes = consulta.AjustesDesde is { } ajustesDesde
            ? await Leer(c, tx, $"""
                SELECT ID, PRODUCTO_ID, CUANDO_FUE FROM INVENTARIO_AJUSTES
                WHERE CUANDO_FUE >= CAST('{ajustesDesde.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}' AS TIMESTAMP)
                """, r => new FilaAjusteDeEleventa(Entero(r, 0), Entero(r, 1), r.GetDateTime(2)), ct)
            : [];
        // Los respaldos de eleventa: que siga ahí lo que escribió el puente (si no, no se aplica nada de esta foto).
        var restauracion = consulta.Huella is { } huella ? await RestauracionDeEleventa.RevisarAsync(c, tx, huella, ct) : null;
        // Un número de caja que no existe allá nunca tendrá turno: se avisa desde la lectura, antes de que alguien cobre. Una eliminada en eleventa
        // («Administrar cajas») sigue ahí, pero lo que se le escribe puede no salir en sus reportes: también se avisa (auditoría 2, A11-58).
        var existen = consulta.Cajas.Count == 0 ? []
            : await Leer(c, tx, $"SELECT ID, ELIMINADA_EN FROM CAJAS WHERE ID IN ({string.Join(",", consulta.Cajas)})", r => (Id: Entero(r, 0), Eliminada: !r.IsDBNull(1)), ct);
        return new DatosDelPiloto
        {
            Turnos = turnos, Cierres = cierres, Devoluciones = devoluciones, Restauracion = restauracion, Ajustes = ajustes,
            CajasQueNoExisten = [.. consulta.Cajas.Except(existen.Select(x => x.Id)).Order()],
            CajasEliminadas = [.. existen.Where(x => x.Eliminada).Select(x => x.Id).Distinct().Order()],
        };
    }

    /// <summary>
    /// Lo cobrado en eleventa para el historial (<see cref="ConsultaDelHistorial"/>): cada tramo por el índice de <c>VENDIDO_EN</c>; los tickets
    /// con una devolución o cancelación desde una hora (<c>DEVOLUCIONES</c> es corta y no tiene índice de fecha), por su número; y los
    /// renglones de todos, por el índice de <c>TICKET_ID</c>, de a mil. Solo lee.
    /// </summary>
    private const string ColumnasDeLosTickets = "SELECT ID, FOLIO, VENDIDO_EN, TOTAL, ESTA_CANCELADO, CREADO_EN, CAJA_ID FROM VENTATICKETS";

    private static FilaTicket Ticket(DbDataReader r) => new(Entero(r, 0), EnteroONulo(r, 1), r.IsDBNull(2) ? null : r.GetDateTime(2), Doble(r, 3),
        Texto(r, 4) is "t" or "T", r.IsDBNull(5) ? null : r.GetDateTime(5), EnteroONulo(r, 6));

    /// <summary>
    /// Esos tickets de eleventa, como están ahora (para revisar una venta «a mano» en la pantalla del puente: si alguno ya no está). Solo lee,
    /// en una transacción de solo lectura; los que ya no existen no vienen.
    /// </summary>
    public static async Task<List<FilaTicket>> LeerTicketsAsync(ServidorEleventa servidor, IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        await using var conexion = new FbConnection(servidor.Cadena());
        await conexion.OpenAsync(ct);
        await using var tx = await SoloLecturaAsync(conexion, ct);
        var tickets = new List<FilaTicket>();
        foreach (var grupo in ListasIn.Grupos(ids))
            tickets.AddRange(await Leer(conexion, tx, $"{ColumnasDeLosTickets} WHERE ID IN ({grupo})", Ticket, ct));
        await tx.CommitAsync(ct);
        return tickets;
    }

    /// <summary>
    /// Lee los tickets de eleventa indicados para el cuadre de punta a punta del corte del día (auditoría 2, A11-56), en solo lectura.
    /// </summary>
    public static async Task<IReadOnlyDictionary<int, TicketEnEleventaParaCuadre>> LeerParaCuadreAsync(
        ServidorEleventa servidor, IReadOnlyCollection<int> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
            return new Dictionary<int, TicketEnEleventaParaCuadre>();
        var leidos = await LeerTicketsAsync(servidor, ids, ct);
        return leidos.ToDictionary(
            t => t.Id,
            t => new TicketEnEleventaParaCuadre(t.Id, t.Folio, ReglasEleventa.Centavos(t.Total), t.Cancelado, t.CreadoEn));
    }

    private static async Task<DatosDelHistorial> LeerDelHistorialAsync(FbConnection c, FbTransaction tx, ConsultaDelHistorial consulta, CancellationToken ct)
    {
        const string columnas = ColumnasDeLosTickets;

        var tickets = new Dictionary<int, FilaTicket>();
        foreach (var tramo in consulta.Tramos)
        {
            var hasta = tramo.Hasta is { } h ? $" AND VENDIDO_EN < {Hora(h)}" : "";
            foreach (var t in await Leer(c, tx, $"{columnas} WHERE VENDIDO_EN >= {Hora(tramo.Desde)}{hasta}", Ticket, ct))
                tickets.TryAdd(t.Id, t);
        }
        if (consulta.DevolucionesDesde is { } desde)
        {
            var devueltos = await Leer(c, tx,
                $"SELECT DISTINCT TICKET_ID FROM DEVOLUCIONES WHERE TICKET_ID IS NOT NULL AND DEVUELTO_EN >= {Hora(desde)}", r => Entero(r, 0), ct);
            foreach (var grupo in ListasIn.Grupos(devueltos.Where(id => !tickets.ContainsKey(id))))
                foreach (var t in await Leer(c, tx, $"{columnas} WHERE ID IN ({grupo})", Ticket, ct))
                    tickets.TryAdd(t.Id, t);
        }
        var lineas = new List<FilaLinea>();
        foreach (var grupo in ListasIn.Grupos(tickets.Values.Where(t => t.VendidoEn is not null).Select(t => t.Id)))
            lineas.AddRange(await Leer(c, tx, $"{ColumnasDeLasLineas} WHERE TICKET_ID IN ({grupo})", Linea, ct));
        var primero = consulta.PrimerTicket
            ? (await Leer(c, tx, "SELECT MIN(VENDIDO_EN) FROM VENTATICKETS", r => r.IsDBNull(0) ? (DateTime?)null : r.GetDateTime(0), ct)).FirstOrDefault()
            : null;
        return new DatosDelHistorial { Tickets = [.. tickets.Values.OrderBy(t => t.Id)], Lineas = lineas, PrimerTicket = primero };
    }

    /// <summary>Una hora de la tienda en el texto de la consulta, al segundo.</summary>
    private static string Hora(DateTime local) =>
        $"CAST('{local.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}' AS TIMESTAMP)";

    /// <summary>Eleventa tiene apartados esos renglones (otra caja, o un intento que se cortó): se arregla solo.</summary>
    public const string Ocupado = "Eleventa está ocupado con esos mismos datos: se vuelve a intentar solo.";

    /// <summary>Cualquier otro error: el texto de Firebird va al registro (<see cref="DetalleParaElRegistro"/>), no a la pantalla.</summary>
    public const string ContestoConError = "Eleventa contestó con un error: se vuelve a intentar solo; si sigue igual, avísale al dueño.";

    /// <summary>La red se cayó a media llamada: se arregla solo.</summary>
    public static string SeCorto(ServidorEleventa servidor) => $"Se cortó la conexión con el eleventa de {servidor.Servidor}: se vuelve a intentar solo.";

    /// <summary>
    /// Por qué no se pudo leer o mandar, dicho para la tienda (Firebird lo dice en inglés y con códigos). Lo que el puente mismo dice
    /// (<see cref="InvalidOperationException"/>, <see cref="ArgumentException"/>) va tal cual; el texto de Firebird, solo al registro.
    /// </summary>
    public static string Explicar(Exception ex, ServidorEleventa servidor) =>
        Traducir(ex, servidor) ?? (ex is InvalidOperationException or ArgumentException ? ex.Message : ContestoConError);

    /// <summary>Para las herramientas de consola, que no tienen registro: lo que no se traduce va como lo dijo Firebird.</summary>
    public static string ExplicarEnConsola(Exception ex, ServidorEleventa servidor) => Traducir(ex, servidor) ?? ex.Message;

    /// <summary>« (Firebird: …)», en un renglón, para el registro del servicio, si la pantalla no dice lo que dijo Firebird; si no, vacío.</summary>
    public static string DetalleParaElRegistro(Exception ex, ServidorEleventa servidor) =>
        ex is FbException && Traducir(ex, servidor) is null ? $" (Firebird: {string.Join(" ", ex.Message.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))})" : "";

    /// <summary>Eleventa no aceptó la clave o no está la base en esa ruta: es de la configuración, no de lo que se manda, y le pasa a todo.</summary>
    public static bool EsDeConfiguracion(Exception ex) => ex is FbException { ErrorCode: 335544472 /* isc_login */ or 335544344 /* isc_io_error */ };

    private static string? Traducir(Exception ex, ServidorEleventa servidor) => ex switch
    {
        // isc_network_error: la PC apagada, otro nombre o IP, el firewall, o la red caída.
        FbException { ErrorCode: 335544721 } => $"No contesta el eleventa de {servidor.Servidor}: revisa que la caja principal esté prendida y en la red.",
        // isc_login
        FbException { ErrorCode: 335544472 } => "Eleventa no aceptó el usuario o la clave de Firebird.",
        // isc_io_error: la ruta de la base no existe en esa PC.
        FbException { ErrorCode: 335544344 } => $"En {servidor.Servidor} no está la base {servidor.Base}.",
        // isc_net_read_err, isc_net_write_err: la red se cayó a media llamada.
        FbException { ErrorCode: 335544726 or 335544727 } or IOException or SocketException => SeCorto(servidor),
        // isc_lock_conflict, isc_deadlock, isc_update_conflict
        FbException f when f.ErrorCode is 335544345 or 335544336 or 335544451 || f.Errors.Any(e => e.Number is 335544345 or 335544336 or 335544451) => Ocupado,
        // Se acabó la espera (la red se cayó a media llamada, o eleventa se quedó callado): se vuelve a intentar.
        TimeoutException or OperationCanceledException => $"El eleventa de {servidor.Servidor} no terminó de contestar a tiempo: se vuelve a intentar.",
        _ when ex.InnerException is IOException or SocketException => SeCorto(servidor),
        _ => null,
    };

    private static async Task<List<T>> Leer<T>(FbConnection c, FbTransaction? tx, string sql, Func<DbDataReader, T> fila, CancellationToken ct)
    {
        await using var comando = new FbCommand(sql, c, tx);
        await using var lector = await comando.ExecuteReaderAsync(ct);
        var filas = new List<T>();
        while (await lector.ReadAsync(ct))
            filas.Add(fila(lector));
        return filas;
    }

    private static string Texto(DbDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i).Trim();
    private static int Entero(DbDataReader r, int i) => Convert.ToInt32(r.GetValue(i));
    private static int? EnteroONulo(DbDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i));
    private static double Doble(DbDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToDouble(r.GetValue(i));
    private static double? DobleONulo(DbDataReader r, int i) => r.IsDBNull(i) ? null : Convert.ToDouble(r.GetValue(i));
}
