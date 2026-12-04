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
        return db.Model.GetEntityTypes()
            .Where(e => e.FindOwnership() is null && e.GetTableName() is not null && LoQueSubeAlCentral.Viaja(e.ClrType))
            .GroupBy(e => e.GetTableName()!, StringComparer.Ordinal)
            .Select(g => TablaQueSeResume.De(g.Single()))
            .OrderBy(t => t.Nombre, StringComparer.Ordinal)
            .ToList();
    });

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
    public static Task<LecturaDelCuadre?> DeLaTiendaAsync(PosDbContext db, IReadOnlyCollection<string>? conTramos = null,
        CancellationToken ct = default, Action<string>? alLeerTabla = null) =>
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
            var (tablas, tramos) = await EnPrioridadBajaAsync(() => Leer(conexion, lectura, conTramos, alLeerTabla, ct));
            return new LecturaDelCuadre(instalacion.SucursalId, instalacion.Epoca, hasta, estructura, tablas, tramos);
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
        Guid sucursal, epoca;
        long hasta;
        using (var leer = replica.CreateCommand())
        {
            leer.Transaction = lectura;
            leer.CommandText = $"SELECT \"Sucursal\", \"Epoca\", \"Hasta\" FROM \"{ReplicasDelCentral.TablaRecibido}\" WHERE \"Id\" = 1";
            using var lector = leer.ExecuteReader();
            if (!lector.Read() || !Guid.TryParse(lector.GetString(0), out sucursal) || !Guid.TryParse(lector.GetString(1), out epoca))
                throw new InvalidOperationException("La réplica no dice de qué sucursal y de qué época es.");
            hasta = lector.GetInt64(2);
        }
        var estructura = Estructura(replica, lectura);
        var (tablas, tramos) = await EnPrioridadBajaAsync(() => Leer(replica, lectura, conTramos, alLeerTabla, ct));
        return new LecturaDelCuadre(sucursal, epoca, hasta, estructura, tablas, tramos);
    }

    /// <summary>La última migración aplicada en la base.</summary>
    private static string Estructura(SqliteConnection conexion, SqliteTransaction lectura)
    {
        using var leer = conexion.CreateCommand();
        leer.Transaction = lectura;
        leer.CommandText = "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\" DESC LIMIT 1";
        return leer.ExecuteScalar() as string ?? "";
    }

    private static (IReadOnlyList<TablaDelResumen> Tablas, IReadOnlyList<TramosDeUnaTabla> Tramos) Leer(SqliteConnection conexion,
        SqliteTransaction lectura, IReadOnlyCollection<string>? conTramos, Action<string>? alLeerTabla, CancellationToken ct)
    {
        // Los nombres pedidos solo se buscan entre los del modelo: nunca van a una consulta.
        var pedidas = conTramos is null ? null : new HashSet<string>(conTramos, StringComparer.Ordinal);
        var forma = new FormaFija();
        var tablas = new List<TablaDelResumen>(Tablas.Count);
        var tramos = new List<TramosDeUnaTabla>();
        foreach (var tabla in Tablas)
        {
            ct.ThrowIfCancellationRequested();
            var deLaTabla = pedidas?.Contains(tabla.Nombre) == true ? new TramoDelCuadre[ContratoDelCuadre.Tramos] : null;
            var (filas, suma) = LeerTabla(conexion, lectura, tabla, forma, deLaTabla, ct);
            tablas.Add(new TablaDelResumen(tabla.Nombre, tabla.Columnas, filas, suma));
            if (deLaTabla is not null)
                tramos.Add(new TramosDeUnaTabla(tabla.Nombre, deLaTabla));
            alLeerTabla?.Invoke(tabla.Nombre);
            // Entre una tabla y otra se suelta el procesador: si algo más quiere correr, va primero.
            Thread.Yield();
        }
        return (tablas, tramos);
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

/// <summary>
/// Lo que se leyó de una base en un mismo momento: de quién es, en qué instante va (su época y su cambio) y el resumen de cada tabla
/// que sube. El de la tienda y el de su réplica son iguales, campo por campo, cuando la réplica es igual al original.
/// </summary>
/// <param name="Hasta">En la tienda, hasta qué cambio le confirmó el central; en la réplica, hasta cuál aplicó.</param>
/// <param name="Estructura">La última migración aplicada en esa base.</param>
/// <param name="Tablas">Cada tabla que sube, por nombre.</param>
/// <param name="Tramos">Los tramos de las tablas que se pidieron (vacío si ninguna).</param>
public sealed record LecturaDelCuadre(Guid Sucursal, Guid Epoca, long Hasta, string Estructura,
    IReadOnlyList<TablaDelResumen> Tablas, IReadOnlyList<TramosDeUnaTabla> Tramos);
