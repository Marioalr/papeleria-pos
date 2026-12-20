using Microsoft.EntityFrameworkCore;

namespace PapeleriaPos.Datos;

/// <summary>
/// Qué tablas que viajan al central le escribe datos cada migración (docs/propuestas/central-subida-y-cuadre.md, «Migraciones que escriben
/// datos»). Para migrar se quitan los disparadores de la bandeja (<see cref="BaseDeDatos.PrepararAsync"/>), así que lo que una migración
/// escribe (<c>UPDATE</c>, <c>INSERT</c>, <c>UpdateData</c>…) no se marca; y en el central la misma migración corrió antes sobre la
/// réplica, cuando las filas de la tienda todavía no llegaban. Con esta lista, al migrar con la bandeja encendida, esas tablas se marcan
/// completas y suben.
/// <para>
/// Cada migración desde la de la bandeja tiene que estar aquí, aunque sea vacía (una prueba lo exige): quien escribe una migración
/// decide. Agregar una columna con su valor por omisión no cuenta: la réplica corre la misma migración y queda igual.
/// </para>
/// </summary>
public static class MigracionesQueEscriben
{
    /// <summary>La migración de la bandeja: de ella en adelante, cada una se declara.</summary>
    public const string Desde = "20261130200130_BandejaDelCentral";

    private static readonly Dictionary<string, string[]> Tablas = new(StringComparer.Ordinal)
    {
        ["20261130200130_BandejaDelCentral"] = [],
        // Columnas nuevas e índices: nada que la réplica no haga igual.
        ["20261130200819_PapelDelInventarioEnImpresiones"] = [],
        ["20261201043502_NumeroDelDia"] = [],
        ["20261201134950_DiaDelNumero"] = [],
        ["20261201184127_RastreoDeCopias"] = [],
        ["20261201221622_ProductosAEleventa"] = [],
        ["20261202135243_RechazosDelCatalogo"] = [],
        // #305: columnas con su valor por omisión, índices y RecepcionesEnEleventa (nueva y vacía, no viaja).
        ["20261202170155_RecibirEnElPos"] = [],
        // #310: dos columnas de VentasLineas, con su valor por omisión.
        ["20261202190512_ServiciosConSuProducto"] = [],
        // Variantes compactas (docs/propuestas/variantes-compactas.md): una columna de ConfiguracionesSucursal, apagada por omisión.
        ["20261204182422_VariantesCompactas"] = [],
        // La marca del historial de eleventa: una tabla nueva y vacía (la llena la lectura, con la bandeja encendida).
        ["20261206212244_HistorialDeEleventa"] = [],
        // A11-61: una columna de EnviosAEleventa y su índice. Su UPDATE escribe en la bandeja hacia eleventa, que no viaja.
        ["20261209081710_TurnoDelPuenteDeCadaEnvio"] = [],
        // Terminar el puente, PR 1: una columna de Variantes, vacía (la llena la lectura): la réplica corre la misma migración y queda igual.
        ["20261211052459_NombreEnEleventa"] = [],
        // Terminar el puente, PR 2: dos columnas de Variantes, vacías (las fija el puente en el primer intento de un alta).
        ["20261211093201_AltaFijaEnEleventa"] = [],
        // 3F PR 2 (A9-10 b): columna Huella en Bitacora, vacía al migrar y llenada desde aquí al guardar.
        ["20261213035642_HuellaEnLaBitacora"] = [],
        // Terminar el puente, PR 4: AperturaPaqueteId en EnviosAEleventa y tabla nueva AperturasEnEleventa (no viajan al central).
        ["20261219231310_AperturaPaqueteEnEleventa"] = [],
        // Terminar el puente, PR 5: Presentacion.Activa (con valor por omisión true) y tabla nueva ExistenciasInicialesEnEleventa (no viaja).
        ["20261219233222_AltasYPaquetesEnEleventa"] = [],
    };

    /// <summary>Las migraciones declaradas (para la prueba).</summary>
    public static IReadOnlyCollection<string> Declaradas => Tablas.Keys;

    /// <summary>Las tablas que viajan a las que <paramref name="migracion"/> les escribe datos; vacío si ninguna o si no está declarada.</summary>
    public static IReadOnlyList<string> DeLaMigracion(string migracion) => Tablas.TryGetValue(migracion, out var tablas) ? tablas : [];

    /// <summary>
    /// Marca completas, en la bandeja, las tablas que escribieron <paramref name="aplicadas"/>: cada fila que no estaba marcada, con su
    /// número nuevo. Lo que ya estaba marcado se queda (también el borrado de una fila que ya no está). Solo con la bandeja encendida.
    /// Devuelve cuántas filas marcó.
    /// </summary>
    public static Task<int> MarcarAsync(PosDbContext db, IEnumerable<string> aplicadas, CancellationToken ct = default) =>
        MarcarTablasAsync(db, aplicadas.SelectMany(DeLaMigracion), ct);

    /// <summary>Marca completas esas tablas (que viajan): cada fila que no estaba marcada. Lo ya marcado se queda.</summary>
    public static async Task<int> MarcarTablasAsync(PosDbContext db, IEnumerable<string> nombres, CancellationToken ct = default)
    {
        var tablas = nombres.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (tablas.Count == 0)
            return 0;
        var marcadas = 0;
        foreach (var nombre in tablas)
        {
            var entidad = db.Model.GetEntityTypes().Single(e => e.FindOwnership() is null && e.GetTableName() == nombre);
            if (!LoQueSubeAlCentral.Viaja(entidad.ClrType))
                throw new InvalidOperationException($"«{nombre}» está en MigracionesQueEscriben pero no viaja.");
            var llave = entidad.FindPrimaryKey()!.Properties.Select(p => $"t.\"{p.GetColumnName()}\"");
            // Los nombres salen del modelo, no de afuera.
            marcadas += await db.Database.ExecuteSqlRawAsync(
                $"INSERT INTO \"{BandejaDelCentral.Tabla}\" (\"Tabla\", \"Llave\") SELECT '{nombre}', json_array({string.Join(", ", llave)}) "
                + $"FROM \"{nombre}\" AS t WHERE true ON CONFLICT (\"Tabla\", \"Llave\") DO NOTHING", ct);
        }
        return marcadas;
    }
}
