using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// El resumen de una base para el cuadre diario (docs/propuestas/central-cuadre.md, «La réplica igual al original»): de cada tabla que
/// sube, cuántas filas tiene y la suma de las huellas de sus filas; y de las tablas que se pidan, además, sus 256 tramos. Es un solo
/// código para los dos lados: la tienda lo corre sobre su base (<see cref="DeLaTiendaAsync"/>) y el central sobre la réplica
/// (<see cref="DeLaReplicaAsync"/>).
/// <para>
/// Qué tablas y qué columnas sale del modelo (<see cref="Tablas"/>): una tabla nueva que viaja entra sola. Todo se lee en una sola
/// lectura de la base, la misma con que se mira en qué cambio va: lo que se escriba mientras tanto no entra, y la lectura no toma
/// el candado de escribir, así que no detiene ningún cobro. Cada tabla se lee una vez, de corrido y sin ordenar, con memoria fija.
/// </para>
/// <para>
/// El cálculo corre en un hilo aparte de prioridad baja y suelta el procesador entre una tabla y otra: lo que atiende a las cajas va
/// primero. (La prioridad es la de Windows, donde corre la tienda; en Linux el sistema no la baja.)
/// </para>
/// </summary>
public static class ResumenDeLaBase
{
    /// <summary>Las tablas que se resumen, por nombre: las que viajan según el modelo de este programa.</summary>
    private static readonly Lazy<IReadOnlyList<TablaQueSeResume>> DelModelo = new(() =>
    {
        using var db = new PosDbContext(BaseDeDatos.Opciones("Data Source=:memory:"));
        return DeUnModelo(db.Model);
    });

    /// <summary>
    /// Las tablas que se resumen de un modelo, por nombre: las de los tipos que viajan. Cada tabla se resume una vez, con las
    /// columnas de un solo tipo: si dos tipos que viajan comparten una tabla (una jerarquía en una sola tabla, o una tabla partida
    /// entre dos tipos), no hay una lista de columnas que sea la de todas sus filas, y se dice cuál tabla y cuáles tipos en lugar
    /// de resumirla mal.
    /// </summary>
    public static IReadOnlyList<TablaQueSeResume> DeUnModelo(IModel modelo) =>
        modelo.GetEntityTypes()
            .Where(e => e.FindOwnership() is null && e.GetTableName() is not null && LoQueSubeAlCentral.Viaja(e.ClrType))
            .GroupBy(e => e.GetTableName()!, StringComparer.Ordinal)
            .Select(g => g.Count() == 1
                ? TablaQueSeResume.De(g.First())
                : throw new InvalidOperationException(
                    $"El cuadre no puede resumir la tabla «{g.Key}»: la comparten {g.Count()} tipos del modelo que viajan "
                    + $"({string.Join(", ", g.Select(e => e.ClrType.Name).Order(StringComparer.Ordinal))}), y cada tabla se resume con las "
                    + "columnas de uno solo. Antes de que esa tabla suba hay que decirle al cuadre qué columnas entran "
                    + "(ResumenDeLaBase.DeUnModelo)."))
            .OrderBy(t => t.Nombre, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Las tablas que se resumen y, de cada una, las columnas que entran en la huella: las mismas tablas y columnas que vigila la
    /// bandeja y que llevan los lotes (<see cref="LoQueSubeAlCentral"/>). Lo que no sube (el PIN, las miniaturas) no se compara.
    /// </summary>
    public static IReadOnlyList<TablaQueSeResume> Tablas => DelModelo.Value;

    /// <summary>
    /// El resumen de la base de la tienda, o nada si no está al día: todavía hay algo marcado después de lo que el central confirmó
    /// (primero se sube), o la base no dice de qué sucursal es. La época, lo confirmado, que no haya marcas y cada tabla salen de la
    /// misma lectura: el resumen es de la base en el cambio <see cref="LecturaDelCuadre.Hasta"/>.
    /// <para>
    /// No decide si toca cuadrar (la bandeja encendida, la subida completa ya hecha, sin modo de prueba): eso es de quien manda.
    /// </para>
    /// </summary>
    /// <param name="conTramos">
    /// Las tablas de las que además se quieren los tramos (quien llama cuida el tope, <see cref="ContratoDelCuadre.TablasConTramosMaximas"/>).
    /// Un nombre que no es de una tabla que sube no hace nada.
    /// </param>
    /// <param name="alLeerTabla">Para las pruebas (algo que pasa a media lectura): se llama al terminar cada tabla, con su nombre.</param>
    /// <param name="losDias">
    /// Lo que además se lee de esa misma lectura, con la conexión, la lectura y la sucursal de la base: el día como negocio
    /// (<see cref="DiasDelCuadre"/>, paso 6d). Corre en el mismo hilo de prioridad baja, después de las tablas. Lo que devuelva queda
    /// en <see cref="LecturaDelCuadre.Dias"/>.
    /// </param>
    public static Task<LecturaDelCuadre?> DeLaTiendaAsync(PosDbContext db, IReadOnlyCollection<string>? conTramos = null,
        CancellationToken ct = default, Action<string>? alLeerTabla = null,
        Func<SqliteConnection, SqliteTransaction, Guid, IReadOnlyList<DiaDelCuadre>?>? losDias = null) =>
        ReportesDeVentas.EnUnMismoMomentoAsync<LecturaDelCuadre?>(db, async () =>
        {
            if (await db.Instalacion.AsNoTracking().Select(i => new { i.SucursalId, i.Epoca }).SingleOrDefaultAsync(ct) is not { } instalacion)
                return null;
            var hasta = await LotesDeLaTienda.ConfirmadoAsync(db, instalacion.Epoca, ct);
            if (await db.PorSubir.AnyAsync(p => p.Cambio > hasta, ct))
                return null;
            var conexion = (SqliteConnection)db.Database.GetDbConnection();
            var lectura = (SqliteTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
            var estructura = Estructura(conexion, lectura);
            var leido = await EnPrioridadBajaAsync(() => Leer(conexion, lectura, conTramos, null, 0, 0, alLeerTabla, ct));
            var dias = losDias is null ? null : await EnPrioridadBajaAsync(() => losDias(conexion, lectura, instalacion.SucursalId));
            return new LecturaDelCuadre(instalacion.SucursalId, instalacion.Epoca, hasta, estructura, leido.Tablas, leido.Tramos) { Dias = dias };
        }, ct);

    /// <summary>
    /// El resumen de una réplica, con su época y hasta qué cambio va (<see cref="ReplicasDelCentral.TablaRecibido"/>), todo de la misma
    /// lectura. Quien llama tiene el candado de esa sucursal: un lote y un cuadre no se cruzan. No escribe nada.
    /// </summary>
    /// <param name="replica">La réplica, ya abierta (<see cref="ReplicasDelCentral.AbrirAsync"/>) y sin una transacción en curso.</param>
    /// <param name="conTramos">Las tablas de las que además se quieren los tramos.</param>
    /// <param name="alLeerTabla">Para las pruebas: se llama al terminar cada tabla, con su nombre.</param>
    public static async Task<LecturaDelCuadre> DeLaReplicaAsync(SqliteConnection replica, IReadOnlyCollection<string>? conTramos = null,
        CancellationToken ct = default, Action<string>? alLeerTabla = null)
    {
        using var lectura = replica.BeginTransaction(deferred: true);
        var instante = Instante(replica, lectura);
        var leido = await EnPrioridadBajaAsync(() => Leer(replica, lectura, conTramos, null, 0, 0, alLeerTabla, ct));
        return new LecturaDelCuadre(instante.Sucursal, instante.Epoca, instante.Hasta, instante.Estructura, leido.Tablas, leido.Tramos);
    }

    /// <summary>
    /// El resumen de una réplica y, de las tablas que la tienda mandó con sus tramos, el detalle de los tramos que no coinciden: las
    /// llaves que el central tiene en ellos, con la huella de cada fila. Todo de la misma lectura, así que el detalle es de la misma
    /// base que el resumen.
    /// <para>
    /// En el detalle caben <paramref name="llavesMaximas"/> llaves y <paramref name="bytesMaximos"/> bytes de JSON entre todas las
    /// tablas, y ese techo es duro: nunca se pasa. Un tramo va entero o no va: si alguno no cupo, su tabla lo dice
    /// (<see cref="DetalleDeUnaTabla.Completo"/>), y si ni uno cupo va sin tramos.
    /// </para>
    /// </summary>
    /// <param name="replica">La réplica, ya abierta y sin una transacción en curso.</param>
    /// <param name="deLaTienda">
    /// Los tramos de la tienda, de las tablas que se van a detallar. Quien llama ya revisó su forma (256 por tabla) y que cada tabla
    /// se compare con las mismas columnas; un nombre que no es de una tabla que sube no hace nada.
    /// </param>
    public static async Task<(LecturaDelCuadre Lectura, IReadOnlyList<DetalleDeUnaTabla> Detalle)> DeLaReplicaConDetalleAsync(
        SqliteConnection replica, IReadOnlyList<TramosDeUnaTabla> deLaTienda, int llavesMaximas = ContratoDelCuadre.LlavesDelDetalleMaximas,
        int bytesMaximos = ContratoDelCuadre.BytesDelDetalleMaximos, CancellationToken ct = default)
    {
        var suyos = deLaTienda.ToDictionary(t => t.Tabla, t => t.Tramos, StringComparer.Ordinal);
        using var lectura = replica.BeginTransaction(deferred: true);
        var instante = Instante(replica, lectura);
        var leido = await EnPrioridadBajaAsync(() => Leer(replica, lectura, null, suyos, llavesMaximas, bytesMaximos, null, ct));
        return (new LecturaDelCuadre(instante.Sucursal, instante.Epoca, instante.Hasta, instante.Estructura, leido.Tablas, leido.Tramos),
            leido.Detalle);
    }

    /// <summary>
    /// De quién es una réplica y en qué instante va, sin leer sus tablas: su sucursal, su época, hasta qué cambio aplicó y su
    /// estructura. Para no calcular un resumen que no se va a comparar.
    /// </summary>
    /// <param name="replica">La réplica, ya abierta y sin una transacción en curso.</param>
    public static InstanteDeLaReplica InstanteDeLaReplica(SqliteConnection replica)
    {
        using var lectura = replica.BeginTransaction(deferred: true);
        return Instante(replica, lectura);
    }

    private static InstanteDeLaReplica Instante(SqliteConnection replica, SqliteTransaction lectura)
    {
        using var leer = replica.CreateCommand();
        leer.Transaction = lectura;
        leer.CommandText = $"SELECT \"Sucursal\", \"Epoca\", \"Hasta\" FROM \"{ReplicasDelCentral.TablaRecibido}\" WHERE \"Id\" = 1";
        using var lector = leer.ExecuteReader();
        if (!lector.Read() || !Guid.TryParse(lector.GetString(0), out var sucursal) || !Guid.TryParse(lector.GetString(1), out var epoca))
            throw new InvalidOperationException("La réplica no dice de qué sucursal y de qué época es.");
        var hasta = lector.GetInt64(2);
        lector.Close();
        return new InstanteDeLaReplica(sucursal, epoca, hasta, Estructura(replica, lectura));
    }

    /// <summary>La última migración aplicada en la base.</summary>
    private static string Estructura(SqliteConnection conexion, SqliteTransaction lectura)
    {
        using var leer = conexion.CreateCommand();
        leer.Transaction = lectura;
        leer.CommandText = "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\" DESC LIMIT 1";
        return leer.ExecuteScalar() as string ?? "";
    }

    private sealed record Leido(IReadOnlyList<TablaDelResumen> Tablas, IReadOnlyList<TramosDeUnaTabla> Tramos,
        IReadOnlyList<DetalleDeUnaTabla> Detalle);

    private static Leido Leer(SqliteConnection conexion, SqliteTransaction lectura, IReadOnlyCollection<string>? conTramos,
        IReadOnlyDictionary<string, IReadOnlyList<TramoDelCuadre>>? deLaTienda, int llavesMaximas, int bytesMaximos,
        Action<string>? alLeerTabla, CancellationToken ct)
    {
        // Los nombres pedidos solo se buscan entre los del modelo: nunca van a una consulta.
        var pedidas = conTramos is null ? null : new HashSet<string>(conTramos, StringComparer.Ordinal);
        var forma = new FormaFija();
        var tablas = new List<TablaDelResumen>(Tablas.Count);
        var tramos = new List<TramosDeUnaTabla>();
        var detalle = new List<DetalleDeUnaTabla>();
        var caben = (long)llavesMaximas;
        // De los bytes se aparta primero lo de cada tabla que va en el detalle, quepan o no sus tramos: lo que queda es para ellos.
        var cabenBytes = bytesMaximos - (deLaTienda?.Keys.Sum(tabla => (long)BytesDeUnaTabla + tabla.Length) ?? 0);
        foreach (var tabla in Tablas)
        {
            ct.ThrowIfCancellationRequested();
            var suyos = deLaTienda?.GetValueOrDefault(tabla.Nombre);
            var deLaTabla = suyos is not null || pedidas?.Contains(tabla.Nombre) == true ? new TramoDelCuadre[ContratoDelCuadre.Tramos] : null;
            var (filas, suma) = LeerTabla(conexion, lectura, tabla, forma, deLaTabla, ct);
            tablas.Add(new TablaDelResumen(tabla.Nombre, tabla.Columnas, filas, suma));
            if (deLaTabla is not null)
                tramos.Add(new TramosDeUnaTabla(tabla.Nombre, deLaTabla));
            if (suyos is not null)
                detalle.Add(Detallar(conexion, lectura, tabla, forma, deLaTabla!, suyos, ref caben, ref cabenBytes, ct));
            alLeerTabla?.Invoke(tabla.Nombre);
            // Entre una tabla y otra se suelta el procesador: si algo más quiere correr, va primero.
            Thread.Yield();
        }
        return new Leido(tablas, tramos, detalle);
    }

    /// <summary>Lo que ocupa en el JSON del detalle una tabla sin sus tramos (su nombre va aparte) y un tramo sin sus llaves, de sobra.</summary>
    private const int BytesDeUnaTabla = 64;
    private const int BytesDeUnTramo = 32;

    /// <summary>
    /// El detalle de una tabla: de los tramos en que la réplica y la tienda no coinciden, las llaves que tiene la réplica con la
    /// huella de cada fila. Cuántas llaves trae cada tramo ya se sabe (se acaban de contar), así que primero se decide cuáles caben
    /// y después se lee la tabla otra vez, quedándose solo con esos.
    /// <para>
    /// Lo que cabe es un techo duro, en llaves (<paramref name="caben"/>) y en bytes del JSON (<paramref name="cabenBytes"/>, ya
    /// sin lo de cada tabla), entre todas las tablas. Un tramo con más llaves de las que caben no se lee. Cuánto pesa cada llave se
    /// sabe hasta leerla: el tramo que al leerlo pasa de los bytes se quita entero y devuelve su sitio. Así nunca se guarda en
    /// memoria más de lo que cabe.
    /// </para>
    /// </summary>
    private static DetalleDeUnaTabla Detallar(SqliteConnection conexion, SqliteTransaction lectura, TablaQueSeResume tabla, FormaFija forma,
        TramoDelCuadre[] aqui, IReadOnlyList<TramoDelCuadre> enLaTienda, ref long caben, ref long cabenBytes, CancellationToken ct)
    {
        var llaves = new List<FilaDelDetalle>?[ContratoDelCuadre.Tramos];
        var pesan = new long[ContratoDelCuadre.Tramos];
        var completo = true;
        var hayQueLeer = false;
        for (var tramo = 0; tramo < ContratoDelCuadre.Tramos; tramo++)
        {
            if (aqui[tramo] == enLaTienda[tramo])
                continue;
            // Un tramo va entero o no va. Si ni uno cabe, la tabla va sin tramos: el techo no se pasa por ninguno.
            if (aqui[tramo].Filas > caben || cabenBytes < BytesDeUnTramo)
            {
                completo = false;
                continue;
            }
            caben -= aqui[tramo].Filas;
            cabenBytes -= BytesDeUnTramo;
            llaves[tramo] = new List<FilaDelDetalle>((int)aqui[tramo].Filas);
            hayQueLeer |= aqui[tramo].Filas > 0;
        }
        // Un tramo que la réplica tiene vacío no necesita otra lectura: va sin llaves, y la tienda sube las suyas.
        if (hayQueLeer)
        {
            using var leer = conexion.CreateCommand();
            leer.Transaction = lectura;
            leer.CommandText = tabla.Leer;
            using var lector = leer.ExecuteReader();
            var valores = new object[tabla.Columnas.Count];
            var filas = 0L;
            while (lector.Read())
            {
                if ((++filas & 0xFFF) == 0)
                    ct.ThrowIfCancellationRequested();
                lector.GetValues(valores);
                forma.Empezar();
                foreach (var posicion in tabla.PosicionesDeLaLlave)
                    forma.Agregar(valores[posicion]);
                var tramo = forma.Tramo();
                if (llaves[tramo] is not { } delTramo)
                    continue;
                var llave = tabla.PosicionesDeLaLlave.Select(posicion => ValorDeFila.DeSqlite(valores[posicion])).ToList();
                forma.Empezar();
                foreach (var valor in valores)
                    forma.Agregar(valor);
                var fila = new FilaDelDetalle(llave, forma.Huella());
                // Lo que pesa de verdad en la respuesta, con su coma: una llave de texto largo o con acentos pesa más que sus letras.
                var pesa = JsonSerializer.SerializeToUtf8Bytes(fila, ContratoDelCuadre.Json).Length + 1;
                if (pesa > cabenBytes)
                {
                    // Este tramo ya no cabe: se quita entero, con lo que llevaba, y su sitio queda para los demás.
                    cabenBytes += pesan[tramo] + BytesDeUnTramo;
                    caben += aqui[tramo].Filas;
                    llaves[tramo] = null;
                    completo = false;
                    continue;
                }
                cabenBytes -= pesa;
                pesan[tramo] += pesa;
                delTramo.Add(fila);
            }
        }
        return new DetalleDeUnaTabla(tabla.Nombre, completo, Enumerable.Range(0, ContratoDelCuadre.Tramos).Where(tramo => llaves[tramo] is not null)
            .Select(tramo => new DetalleDeUnTramo(tramo, llaves[tramo]!)).ToList());
    }

    /// <summary>Una tabla, de corrido: cuántas filas y la suma de sus huellas; y, si se piden, lo mismo repartido en sus tramos.</summary>
    private static (long Filas, SumaDelCuadre Suma) LeerTabla(SqliteConnection conexion, SqliteTransaction lectura, TablaQueSeResume tabla,
        FormaFija forma, TramoDelCuadre[]? tramos, CancellationToken ct)
    {
        using var leer = conexion.CreateCommand();
        leer.Transaction = lectura;
        leer.CommandText = tabla.Leer;
        using var lector = leer.ExecuteReader();
        var valores = new object[tabla.Columnas.Count];
        var filas = 0L;
        var suma = SumaDelCuadre.Cero;
        while (lector.Read())
        {
            if ((++filas & 0xFFF) == 0)
                ct.ThrowIfCancellationRequested();
            // Cada valor como lo guarda SQLite, sin convertir: igual que en los lotes.
            lector.GetValues(valores);
            forma.Empezar();
            foreach (var valor in valores)
                forma.Agregar(valor);
            var huella = forma.Huella();
            suma += huella;
            if (tramos is null)
                continue;
            forma.Empezar();
            foreach (var posicion in tabla.PosicionesDeLaLlave)
                forma.Agregar(valores[posicion]);
            var tramo = forma.Tramo();
            tramos[tramo] = new TramoDelCuadre(tramos[tramo].Filas + 1, tramos[tramo].Suma + huella);
        }
        return (filas, suma);
    }

    /// <summary>
    /// Corre el cálculo en un hilo propio de prioridad baja y espera a que termine. La conexión no se usa desde ningún otro lado
    /// mientras tanto: quien llama solo espera.
    /// </summary>
    private static Task<T> EnPrioridadBajaAsync<T>(Func<T> calcular)
    {
        var fin = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                fin.SetResult(calcular());
            }
            catch (OperationCanceledException ex)
            {
                fin.SetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                fin.SetException(ex);
            }
        })
        { IsBackground = true, Name = "Cuadre", Priority = ThreadPriority.BelowNormal }.Start();
        return fin.Task;
    }
}

/// <summary>
/// Una tabla que se resume: su llave en el orden del modelo (el de <c>PorSubir.Llave</c>) y las columnas que entran en la huella de cada
/// fila, que son la llave y las que suben, ordenadas por nombre.
/// </summary>
public sealed record TablaQueSeResume(string Nombre, IReadOnlyList<string> Llave, IReadOnlyList<string> Columnas)
{
    /// <summary>La consulta que lee la tabla entera, con las columnas en el orden de <see cref="Columnas"/>.</summary>
    internal string Leer { get; } = $"SELECT {string.Join(", ", Columnas.Select(c => $"\"{c}\""))} FROM \"{Nombre}\"";

    /// <summary>Dónde está cada columna de la llave entre <see cref="Columnas"/>.</summary>
    internal IReadOnlyList<int> PosicionesDeLaLlave { get; } = Llave.Select(c => Columnas.ToList().IndexOf(c)).ToList();

    internal static TablaQueSeResume De(IEntityType entidad)
    {
        var llave = entidad.FindPrimaryKey()!.Properties.Select(p => p.GetColumnName()).ToList();
        // La llave siempre, y lo que sube: lo mismo que lleva un lote (LotesDeLaTienda) y que guarda la réplica (AplicadorDeLotes).
        var columnas = entidad.GetProperties()
            .Where(p => llave.Contains(p.GetColumnName()) || LoQueSubeAlCentral.Sube(entidad.ClrType, p.Name))
            .Select(p => p.GetColumnName())
            .Order(StringComparer.Ordinal)
            .ToList();
        return new TablaQueSeResume(entidad.GetTableName()!, llave, columnas);
    }
}

/// <summary>De quién es una réplica y en qué instante va: su época, hasta qué cambio aplicó y su última migración.</summary>
public sealed record InstanteDeLaReplica(Guid Sucursal, Guid Epoca, long Hasta, string Estructura);

/// <summary>
/// Lo que se leyó de una base en un mismo momento: de quién es, en qué instante va (su época y su cambio) y el resumen de cada tabla
/// que sube. El de la tienda y el de su réplica son iguales, campo por campo, cuando la réplica es igual al original.
/// </summary>
/// <param name="Hasta">En la tienda, hasta qué cambio le confirmó el central; en la réplica, hasta cuál aplicó.</param>
/// <param name="Estructura">La última migración aplicada en esa base.</param>
/// <param name="Tablas">Cada tabla que sube, por nombre.</param>
/// <param name="Tramos">Los tramos de las tablas que se pidieron (vacío si ninguna).</param>
public sealed record LecturaDelCuadre(Guid Sucursal, Guid Epoca, long Hasta, string Estructura,
    IReadOnlyList<TablaDelResumen> Tablas, IReadOnlyList<TramosDeUnaTabla> Tramos)
{
    /// <summary>El día como negocio, de esa misma lectura, si se pidió (<see cref="DiasDelCuadre"/>); nulo si no.</summary>
    public IReadOnlyList<DiaDelCuadre>? Dias { get; init; }
}
