using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// El verbo <c>central-cuadre</c> (docs/propuestas/central-cuadre.md, «Lo que se ve»): en la máquina del central, cómo va el cuadre
/// de cada sucursal. Nunca enseña importes, salvo cuando se pide a propósito el corte de un día sobre la réplica con
/// <c>--dia F --con-importes</c>.
/// <code>
/// PapeleriaPos.Servicio central-cuadre                                  resumen por sucursal (sin importes)
/// PapeleriaPos.Servicio central-cuadre --sucursal &lt;id o nombre&gt;         últimos 30 días, un renglón por día
/// PapeleriaPos.Servicio central-cuadre --dia AAAA-MM-DD --con-importes  corte de ese día sobre la réplica
/// </code>
/// </summary>
public static class CuadreEnLaConsola
{
    public const string Verbo = "central-cuadre";
    public const string OpcionSucursal = "--sucursal";
    public const string OpcionDia = "--dia";
    public const string OpcionConImportes = "--con-importes";
    public const string OpcionPiloto = "--piloto";

    private static readonly CultureInfo EsMx = CultureInfo.GetCultureInfo("es-MX");

    public static async Task<int> CorrerAsync(IConfiguration configuracion, string[] argumentos, TextWriter salida, TextWriter errores,
        TimeProvider? reloj = null)
    {
        if (!TryParseArgs(argumentos, out var sucursalFiltro, out var dia, out var conImportes, out var piloto, out var errorUso))
        {
            await errores.WriteLineAsync(errorUso);
            return 2;
        }
        if (dia is not null && !conImportes)
        {
            await errores.WriteLineAsync($"Por seguridad, {Verbo} no enseña importes sin pedirlos a propósito: agrega {OpcionConImportes}.");
            return 2;
        }
        if (conImportes && dia is null)
        {
            await errores.WriteLineAsync($"Uso: {Verbo} {OpcionDia} AAAA-MM-DD {OpcionConImportes} [{OpcionSucursal} <sucursal>].");
            return 2;
        }

        var ahoraUtc = (reloj ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        var carpeta = RutasServicio.CarpetaDeDatos(configuracion);
        ModoCentral.PrepararCarpeta(carpeta);
        await CentralDbContext.PrepararAsync(carpeta);
        var replicas = new ReplicasDelCentral(carpeta, reloj);
        await using var db = new CentralDbContext(CentralDbContext.Opciones(carpeta));

        if (dia is { } fecha && conImportes)
            return await CorteConImportesAsync(db, replicas, sucursalFiltro, fecha, piloto, reloj ?? TimeProvider.System, salida, errores);

        if (sucursalFiltro is not null)
            return await UltimosTreintaDiasAsync(db, sucursalFiltro, ahoraUtc, salida, errores);

        return await ResumenPorSucursalAsync(db, replicas, salida);
    }

    private static async Task<int> ResumenPorSucursalAsync(CentralDbContext db, ReplicasDelCentral replicas, TextWriter salida)
    {
        var sucursales = await db.Sucursales.AsNoTracking().OrderBy(s => s.Nombre).ToListAsync();
        if (sucursales.Count == 0)
        {
            await salida.WriteLineAsync("Ninguna sucursal enlazada.");
            return 0;
        }

        await salida.WriteLineAsync("Cuadre por sucursal (hora del central, en centro de México; sin importes):");
        foreach (var s in sucursales)
        {
            var ultimo = await db.Cuadres.AsNoTracking().Where(c => c.SucursalId == s.Id)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
            var conDia = await db.Cuadres.AsNoTracking().Where(c => c.SucursalId == s.Id && c.DiasComparados > 0)
                .OrderByDescending(c => c.Id).FirstOrDefaultAsync();
            var siguen = CuadreDelCentral.TablasQueSiguen(ultimo?.SiguenDistintas);
            var enCorreccion = siguen.Where(t => !t.EnDiferencia).Select(t => t.Tabla).ToList();
            var enDiferencia = siguen.Where(t => t.EnDiferencia).Select(t => t.Tabla).ToList();
            var diasDistintos = CuadreDelCentral.DiasDistintos(conDia?.Dias);

            var quitadas = await db.FilasQuitadas.AsNoTracking().Where(f => f.SucursalId == s.Id)
                .GroupBy(f => f.Tabla).Select(g => new { Tabla = g.Key, Cuantas = g.Count() })
                .OrderBy(g => g.Tabla).ToListAsync();
            var totalQuitadas = quitadas.Sum(q => q.Cuantas);
            var quitadasTexto = totalQuitadas == 0 ? "0"
                : $"{totalQuitadas} ({string.Join(", ", quitadas.Select(q => $"{q.Tabla}: {q.Cuantas}"))})";

            var sueltasTexto = await ReferenciasSueltasTextoAsync(replicas.RutaDe(s.Id));

            await salida.WriteLineAsync(
                $"- {s.Nombre} ({s.Id}): último cuadre {Hora(ultimo?.FechaUtc)}, resultado {ultimo?.Resultado ?? "sin cuadre"}.");
            await salida.WriteLineAsync(
                $"  Tablas en corrección: {(enCorreccion.Count == 0 ? "ninguna" : string.Join(", ", enCorreccion))}; "
                + $"en diferencia: {(enDiferencia.Count == 0 ? "ninguna" : string.Join(", ", enDiferencia))}.");
            await salida.WriteLineAsync(
                $"  Días/partidas: {(conDia is null ? "sin comparar" : diasDistintos.Count == 0 ? "coinciden" : PartidasDelCorte.EnPalabras(diasDistintos))}.");
            await salida.WriteLineAsync(
                $"  Filas quitadas por choque: {quitadasTexto}; referencias sueltas: {sueltasTexto}.");
        }
        return 0;
    }

    private static async Task<int> UltimosTreintaDiasAsync(CentralDbContext db, string filtro, DateTime ahoraUtc,
        TextWriter salida, TextWriter errores)
    {
        var sucursal = await BuscarSucursalAsync(db, filtro, errores);
        if (sucursal is null)
            return 1;

        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahoraUtc));
        var desde = hoy.AddDays(-29);
        var desdeUtc = HoraMexico.AUtc(desde.ToDateTime(TimeOnly.MinValue));
        var cuadres = await db.Cuadres.AsNoTracking()
            .Where(c => c.SucursalId == sucursal.Id && c.FechaUtc >= desdeUtc)
            .OrderBy(c => c.Id)
            .ToListAsync();
        var porDia = cuadres.GroupBy(c => DateOnly.FromDateTime(HoraMexico.ALocal(c.FechaUtc)))
            .ToDictionary(g => g.Key, g => g.ToList());

        await salida.WriteLineAsync($"Cuadres de {sucursal.Nombre} ({sucursal.Id}), últimos 30 días:");
        for (var i = 29; i >= 0; i--)
        {
            var dia = hoy.AddDays(-i);
            if (!porDia.TryGetValue(dia, out var delDia) || delDia.Count == 0)
            {
                await salida.WriteLineAsync($"{dia:yyyy-MM-dd}: sin cuadres");
                continue;
            }
            var resumenResultados = string.Join(", ", delDia.GroupBy(c => c.Resultado)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => $"{g.Key}: {g.Count()}"));
            var tablasDistintas = delDia.SelectMany(c => CuadreDelCentral.TablasDistintas(c).Select(d => d.Tabla)
                    .Concat(CuadreDelCentral.TablasQueSiguen(c.SiguenDistintas).Where(t => t.EnDiferencia).Select(t => t.Tabla)))
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var diasConDiferencia = delDia.Where(c => c.DiasComparados > 0)
                .SelectMany(c => CuadreDelCentral.DiasDistintos(c.Dias))
                .GroupBy(d => d.Fecha)
                .Select(g => new DiaDistinto(g.Key, g.SelectMany(x => x.Partidas).Distinct(StringComparer.Ordinal).ToList()))
                .OrderByDescending(d => d.Fecha)
                .ToList();
            var diferencias = tablasDistintas.Count + diasConDiferencia.Count;
            if (diferencias == 0)
            {
                await salida.WriteLineAsync($"{dia:yyyy-MM-dd}: {delDia.Count} cuadres ({resumenResultados}), 0 diferencias");
                continue;
            }
            var partes = new List<string>();
            if (tablasDistintas.Count > 0)
                partes.Add($"tablas: {string.Join(", ", tablasDistintas)}");
            if (diasConDiferencia.Count > 0)
                partes.Add($"días: {PartidasDelCorte.EnPalabras(diasConDiferencia)}");
            await salida.WriteLineAsync(
                $"{dia:yyyy-MM-dd}: {delDia.Count} cuadres ({resumenResultados}), diferencias en {string.Join("; ", partes)}");
        }
        return 0;
    }

    private static async Task<int> CorteConImportesAsync(CentralDbContext db, ReplicasDelCentral replicas, string? filtro,
        DateOnly dia, bool piloto, TimeProvider reloj, TextWriter salida, TextWriter errores)
    {
        List<SucursalEnlazada> sucursales;
        if (filtro is not null)
        {
            var una = await BuscarSucursalAsync(db, filtro, errores);
            if (una is null)
                return 1;
            sucursales = [una];
        }
        else
            sucursales = await db.Sucursales.AsNoTracking().OrderBy(s => s.Nombre).ToListAsync();

        if (sucursales.Count == 0)
        {
            await salida.WriteLineAsync("Ninguna sucursal enlazada.");
            return 0;
        }

        foreach (var s in sucursales)
        {
            var ruta = replicas.RutaDe(s.Id);
            await salida.WriteLineAsync($"Corte del {dia:yyyy-MM-dd} — {s.Nombre} ({s.Id}):");
            if (!File.Exists(ruta) || !ReplicasDelCentral.EsSqlite(ruta))
            {
                await salida.WriteLineAsync("  Sin réplica disponible.");
                continue;
            }
            await using var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
            await conexion.OpenAsync();
            await using (var soloLeer = conexion.CreateCommand())
            {
                soloLeer.CommandText = "PRAGMA query_only = 1;";
                await soloLeer.ExecuteNonQueryAsync();
            }
            await using var replicaDb = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(conexion).Options)
            {
                Reloj = reloj,
            };
            var corte = await new RegistroCorteDelDia(replicaDb).ArmarAsync(
                s.Id, dia, new Dictionary<Guid, PresenciaDeCaja>(), piloto: piloto, porDepartamento: true, conUtilidad: true, conCuadreEleventa: false);

            await salida.WriteLineAsync(
                $"  Tickets: {corte.Tickets} | Vendido: {Dinero(corte.VendidoCentavos)} | Impresiones: {Dinero(corte.ImpresionesCentavos)}");
            await salida.WriteLineAsync(
                $"  Cobros — Efectivo: {Dinero(corte.EfectivoCentavos)} | Tarjeta: {Dinero(corte.TarjetaCentavos)} | "
                + $"Transferencia: {Dinero(corte.TransferenciaCentavos)} | Fiado: {Dinero(corte.FiadoCentavos)}");
            if (corte.TransferenciasPorVerificar > 0 || corte.TransferenciasRechazadas > 0)
                await salida.WriteLineAsync(
                    $"  Transferencias — Por verificar: {corte.TransferenciasPorVerificar} | "
                    + $"Rechazadas: {corte.TransferenciasRechazadas} ({Dinero(corte.TransferenciasRechazadasCentavos)})");
            await salida.WriteLineAsync(
                $"  Entradas: {Dinero(corte.EntradasCentavos)} | "
                + $"Salidas: {corte.Salidas.Sum(x => x.Veces)} ({Dinero(corte.Salidas.Sum(x => x.MontoCentavos))}) | "
                + $"Devoluciones: {corte.Devoluciones} ({Dinero(corte.DevolucionesCentavos)}) | "
                + $"Cancelaciones: {corte.Cancelaciones} ({Dinero(corte.CancelacionesCentavos)}) | "
                + $"Abonos: {corte.Abonos} ({Dinero(corte.AbonosCentavos)})");
            foreach (var sal in corte.Salidas)
                await salida.WriteLineAsync($"    Salida «{sal.Motivo}» ({sal.Veces}): {Dinero(sal.MontoCentavos)}");
            foreach (var t in corte.Turnos)
                await salida.WriteLineAsync(
                    $"  Turno {t.Caja} ({t.Cajero}): {t.Tickets} tickets, vendido {Dinero(t.VendidoCentavos)}, "
                    + $"tarjeta {Dinero(t.TarjetaCentavos)}, transferencia {Dinero(t.TransferenciaCentavos)}"
                    + (t.EsperadoCentavos is { } esp ? $", esperado {Dinero(esp)}" : "")
                    + (t.ContadoCentavos is { } con ? $", contado {Dinero(con)}" : "")
                    + (t.DiferenciaCentavos is { } dif ? $", diferencia {Dinero(dif)}" : ""));
            if (corte.Utilidad is { } util)
                await salida.WriteLineAsync(
                    $"  Utilidad — Venta con costo: {Dinero(util.VentaCentavos)} | Costo: {Dinero(util.CostoCentavos)} | "
                    + $"Utilidad: {Dinero(util.UtilidadCentavos)} | Servicios sin costo: {Dinero(util.ServiciosSinCostoCentavos)}");
            if (corte.PorDepartamento is { } deptos)
            {
                await salida.WriteLineAsync(
                    $"  Por departamento — Total: {Dinero(deptos.TotalCentavos)} | "
                    + $"Impresiones: {Dinero(deptos.ImpresionesCentavos)} | Artículo común: {Dinero(deptos.ArticuloComunCentavos)}");
                foreach (var d in deptos.Departamentos)
                    await salida.WriteLineAsync(
                        $"    {d.Departamento}: venta {Dinero(d.VentaCentavos)}"
                        + (d.CostoCentavos is { } costo ? $", costo {Dinero(costo)}, utilidad {Dinero(d.UtilidadCentavos ?? 0)}" : ""));
            }
            await salida.WriteLineAsync(corte.Cierre is { } cierre
                ? $"  Cierre del día: {cierre.CerradoLocal:yyyy-MM-dd HH:mm} por {cierre.CerradoPor}"
                : "  Cierre del día: abierto");
        }
        return 0;
    }

    private static async Task<string> ReferenciasSueltasTextoAsync(string ruta)
    {
        if (!File.Exists(ruta) || !ReplicasDelCentral.EsSqlite(ruta))
            return "0";
        try
        {
            await using var conexion = new SqliteConnection(ReplicasDelCentral.Cadena(ruta));
            await conexion.OpenAsync();
            await using (var soloLeer = conexion.CreateCommand())
            {
                soloLeer.CommandText = "PRAGMA query_only = 1;";
                await soloLeer.ExecuteNonQueryAsync();
            }
            var sueltas = await CuadreDelCentral.ReferenciasSueltasAsync(conexion);
            return sueltas.Count == 0
                ? "0"
                : $"{sueltas.Sum(r => r.Cuantas)} ({string.Join(", ", sueltas.Select(r => $"{r.Tabla} → {r.Padre}: {r.Cuantas}"))})";
        }
        catch (SqliteException)
        {
            return "no se pudo revisar";
        }
    }

    private static async Task<SucursalEnlazada?> BuscarSucursalAsync(CentralDbContext db, string filtro, TextWriter errores)
    {
        if (Guid.TryParse(filtro, out var id))
        {
            var porId = await db.Sucursales.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id);
            if (porId is null)
                await errores.WriteLineAsync($"No hay ninguna sucursal enlazada con Id {id}.");
            return porId;
        }
        var porNombre = await db.Sucursales.AsNoTracking()
            .Where(s => s.Nombre.ToLower() == filtro.ToLower())
            .ToListAsync();
        if (porNombre.Count == 1)
            return porNombre[0];
        await errores.WriteLineAsync(porNombre.Count == 0
            ? $"No hay ninguna sucursal enlazada llamada «{filtro}»."
            : $"Hay {porNombre.Count} sucursales llamadas «{filtro}»; indica su Id.");
        return null;
    }

    private static bool TryParseArgs(string[] args, out string? sucursal, out DateOnly? dia, out bool conImportes, out bool piloto,
        out string error)
    {
        (sucursal, dia, conImportes, piloto, error) = (null, null, false, false, "");
        var uso = $"Uso: {Verbo} [{OpcionSucursal} <sucursal>] [{OpcionDia} AAAA-MM-DD {OpcionConImportes}]";
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case OpcionSucursal when i + 1 < args.Length && sucursal is null:
                    sucursal = args[++i];
                    break;
                case OpcionDia when i + 1 < args.Length && dia is null:
                    var fechaTexto = args[++i];
                    if (!DateOnly.TryParseExact(fechaTexto, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha))
                    {
                        error = $"La fecha «{fechaTexto}» no tiene el formato AAAA-MM-DD.";
                        return false;
                    }
                    dia = fecha;
                    break;
                case OpcionConImportes when !conImportes:
                    conImportes = true;
                    break;
                case OpcionPiloto when !piloto:
                    piloto = true;
                    break;
                default:
                    error = uso;
                    return false;
            }
        }
        if (sucursal is not null && dia is not null && !conImportes)
        {
            error = $"Por seguridad, {Verbo} no enseña importes sin pedirlos a propósito: agrega {OpcionConImportes}.";
            return false;
        }
        return true;
    }

    private static string Hora(DateTime? utc) => utc is { } u ? $"{HoraMexico.ALocal(u):yyyy-MM-dd HH:mm}" : "nunca";

    private static string Dinero(long centavos) => (centavos / 100m).ToString("C2", EsMx);
}
