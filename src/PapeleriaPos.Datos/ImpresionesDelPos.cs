using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Telegram;

namespace PapeleriaPos.Datos;

/// <summary>
/// Los servicios del módulo de impresión (src/Impresiones) sobre la base del POS, cada uno con el puerto
/// (<see cref="PosParaImpresiones"/>) en el mismo contexto: lo que guarda el módulo y los avisos que da quedan en la misma
/// transacción. La venta, las devoluciones y el resumen del día usan <see cref="EnLaVenta"/>, nunca las tablas del módulo.
/// </summary>
public static class ImpresionesDelPos
{
    /// <summary>Lo que la venta hace con las impresiones: cobrarlas, regresarlas a por cobrar y el resumen del día.</summary>
    public static ImpresionesEnLaVenta EnLaVenta(PosDbContext db) => new(db, Pos(db));

    /// <summary>Los trabajos de impresión: registrarlos con su precio, lo que falta cobrar, cotizar y las copias.</summary>
    public static RegistroImpresiones Registro(PosDbContext db) => new(db, Pos(db));

    /// <summary>Marcar impresiones como servicio (2026-11-28): solo para medir, se cobran como impresiones.</summary>
    public static RegistroServiciosDeImpresion Servicios(PosDbContext db) => new(db, Pos(db));

    /// <summary>Las impresoras de cada sucursal: cuáles hay, sus lecturas, su contador y su calibración.</summary>
    public static ServicioImpresora Impresora(PosDbContext db) => new(db, Pos(db));

    /// <summary>Las cotizaciones guardadas, lo habitual de cada impresora y lo cotizado contra lo impreso (2026-11-08).</summary>
    public static RegistroCotizaciones Cotizaciones(PosDbContext db) => new(db, Pos(db));

    /// <summary>
    /// Quita la miniatura de lo que se cobró o quedó como no vendido antes de <paramref name="antesUtc"/>: solo sirve para reconocer lo
    /// que falta cobrar (F2). Es la primera página de lo que imprimió un cliente: sin esto se queda para siempre, aquí y en cada
    /// respaldo. Regresa cuántas quitó.
    /// </summary>
    public static int QuitarMiniaturasViejas(PosDbContext db, DateTime antesUtc) =>
        db.Set<TrabajoImpresion>().Where(t => t.Miniatura != null && t.Cobro != EstadoCobroImpresion.PorCobrar && t.CobroUtc < antesUtc)
            .ExecuteUpdate(t => t.SetProperty(x => x.Miniatura, (byte[]?)null));

    /// <summary>
    /// Cambia por uno neutro (<see cref="TrabajoImpresion.NombreNeutro"/>) el nombre del documento de lo que se cobró o quedó como no vendido
    /// antes de <paramref name="antesUtc"/> (auditoría 2, A6-15): lo que llega de WhatsApp o de una página oficial trae el nombre que le puso el
    /// cliente, o su CURP. Como la miniatura, solo sirve para reconocer lo que falta cobrar (F2), y sin esto se quedaba para siempre, aquí, en
    /// cada respaldo y en el Excel de las impresiones. También en lo que se trajo de Control Print (lo cobrado aquí y su historial) y en las
    /// cotizaciones ya vencidas. Lo que parecía un servicio se queda con un nombre que el reporte sigue contando como ese servicio. Regresa
    /// cuántos cambió.
    /// </summary>
    public static int QuitarNombresViejos(PosDbContext db, DateTime antesUtc)
    {
        var neutros = TrabajoImpresion.NombresNeutros.ToList();
        // Solo lo impreso desde una PC: las copias y las tarjetas del contador ya llevan un nombre del POS («Copias…»).
        var cambiados = Neutralizar(
            db.Set<TrabajoImpresion>().AsNoTracking()
                .Where(t => t.Tipo == TipoTrabajoImpresion.Impresion && t.Cobro != EstadoCobroImpresion.PorCobrar && t.CobroUtc < antesUtc
                            && !neutros.Contains(t.Documento))
                .Select(t => new Nombre(t.Id, t.Documento, t.Caras)).ToList(),
            (ids, nuevo) => db.Set<TrabajoImpresion>().Where(t => ids.Contains(t.Id)).ExecuteUpdate(u => u.SetProperty(t => t.Documento, nuevo)));
        cambiados += Neutralizar(
            db.Set<TrabajoControlPrintCobrado>().AsNoTracking().Where(t => t.CobradoUtc < antesUtc && !neutros.Contains(t.Documento))
                .Select(t => new Nombre(t.Id, t.Documento, null)).ToList(),
            (ids, nuevo) => db.Set<TrabajoControlPrintCobrado>().Where(t => ids.Contains(t.Id)).ExecuteUpdate(u => u.SetProperty(t => t.Documento, nuevo)));
        cambiados += Neutralizar(
            db.Set<TrabajoHistorialControlPrint>().AsNoTracking().Where(t => t.DetectadoUtc < antesUtc && !neutros.Contains(t.Documento))
                .Select(t => new Nombre(t.Id, t.Documento, t.Caras)).ToList(),
            (ids, nuevo) => db.Set<TrabajoHistorialControlPrint>().Where(t => ids.Contains(t.Id)).ExecuteUpdate(u => u.SetProperty(t => t.Documento, nuevo)));
        // Una cotización solo se liga con lo que se imprime mientras vale (CotizacionImpresion.Coincide): ya vencida, el nombre no sirve.
        cambiados += Neutralizar(
            db.Set<CotizacionImpresion>().AsNoTracking().Where(c => c.VenceUtc < antesUtc && !neutros.Contains(c.Documento))
                .Select(c => new Nombre(c.Id, c.Documento, c.Caras)).ToList(),
            (ids, nuevo) => db.Set<CotizacionImpresion>().Where(c => ids.Contains(c.Id)).ExecuteUpdate(u => u.SetProperty(c => c.Documento, nuevo)));
        return cambiados;
    }

    private sealed record Nombre(Guid Id, string Documento, int? Caras);

    /// <summary>Cuántos se mandan en cada cambio: pocos parámetros por consulta aunque la primera vez sean miles.</summary>
    private const int PorCambio = 500;

    /// <summary>Los que no tienen ya el suyo (los del panel de los trámites se quedan como están), agrupados por el nombre que les toca.</summary>
    private static int Neutralizar(IReadOnlyList<Nombre> leidos, Func<List<Guid>, string, int> cambiar)
    {
        var cambiados = 0;
        foreach (var grupo in leidos.Select(l => (l.Id, Nuevo: TrabajoImpresion.NombreNeutro(l.Documento, l.Caras), l.Documento))
                     .Where(l => l.Nuevo != l.Documento).GroupBy(l => l.Nuevo))
        {
            foreach (var parte in grupo.Select(l => l.Id).Chunk(PorCambio))
                cambiados += cambiar([.. parte], grupo.Key);
        }
        return cambiados;
    }

    /// <summary>Las hojas en las charolas de cada impresora y su aviso en el «!» de la caja (2026-11-28).</summary>
    public static PapelDeLasImpresoras Papel(PosDbContext db) => new(db, Pos(db));

    /// <summary>El puerto solo, sobre esa base (para lo que el módulo hace sin sus servicios, como la vigilancia).</summary>
    public static IPosParaImpresiones Pos(PosDbContext db) => new PosParaImpresiones(db);
}

/// <summary>
/// El POS visto desde el módulo de impresión (<see cref="IPosParaImpresiones"/>), sobre su base: la hora de la base, las
/// cajas, el horario de la sucursal y los avisos, que salen como las alertas de Telegram de siempre (tinta, impresora sin
/// responder y hojas faltantes), con lo que la sucursal tenga apagado. Los avisos quedan en el contexto, sin guardar: se
/// guardan con lo que guarde el módulo, que usa este mismo contexto.
/// </summary>
public sealed class PosParaImpresiones(PosDbContext db) : IPosParaImpresiones
{
    public TimeProvider Reloj => db.Reloj;

    public async Task<CajaDelPos?> CajaAsync(Guid cajaId, CancellationToken ct = default) =>
        await db.Cajas.FindAsync([cajaId], ct) is { } caja ? new CajaDelPos(caja.Id, caja.SucursalId, caja.Nombre) : null;

    public async Task<CajaDelPos?> CajaPrincipalAsync(Guid sucursalId, CancellationToken ct = default) =>
        await db.Cajas.AsNoTracking().Where(c => c.SucursalId == sucursalId && c.Activa).OrderByDescending(c => c.EsPrincipal).ThenBy(c => c.Serie)
            .Select(c => new CajaDelPos(c.Id, c.SucursalId, c.Nombre)).FirstOrDefaultAsync(ct);

    public bool Avisar(Guid sucursalId, AvisoImpresiones tipo, string texto, string? clave = null) =>
        AlertasTelegram.Avisar(db, sucursalId, Alerta(tipo), texto, clave);

    public async Task PonerAvisoAsync(Guid sucursalId, string clave, NivelAviso nivel, string titulo, string texto, AccionDeAviso? accion = null,
        Guid? cajaId = null, CancellationToken ct = default) =>
        await new RegistroAvisos(db).PonerAsync(new AvisoNuevo(sucursalId, ModulosDeAvisos.Impresiones.Clave, clave, nivel, titulo, texto,
            accion?.Accion, accion?.Texto, accion?.Datos, cajaId), ct);

    public async Task QuitarAvisosAsync(Guid sucursalId, string prefijo, IReadOnlyCollection<string>? excepto = null, CancellationToken ct = default) =>
        await new RegistroAvisos(db).QuitarAsync(sucursalId, ModulosDeAvisos.Impresiones.Clave, prefijo, excepto, ct);

    public bool FueraDeHorario(Guid sucursalId, DateTime utc) =>
        AlertasTelegram.Configuracion(db, sucursalId).FueraDeHorario(HoraMexico.ALocal(utc));

    public async Task<IReadOnlyDictionary<Guid, decimal>> CostosPapelPorHojaAsync(Guid sucursalId, IReadOnlyCollection<Guid> variantes,
        CancellationToken ct = default)
    {
        if (variantes.Count == 0)
            return new Dictionary<Guid, decimal>();
        var ids = variantes.Distinct().ToList();
        var resultado = new Dictionary<Guid, decimal>();
        var existencias = await db.Existencias.AsNoTracking()
            .Where(e => e.SucursalId == sucursalId && ids.Contains(e.VarianteId))
            .ToListAsync(ct);
        foreach (var e in existencias)
            if (e.CostoPromedio is { } promedio and > 0)
                resultado[e.VarianteId] = promedio / 100m;
        var faltan = ids.Where(id => !resultado.ContainsKey(id)).ToList();
        if (faltan.Count > 0)
        {
            var ultimos = await db.ProveedoresVariantes.AsNoTracking()
                .Where(p => faltan.Contains(p.VarianteId) && p.UltimoCostoCentavos > 0)
                .OrderByDescending(p => p.UltimaCompraUtc)
                .ToListAsync(ct);
            foreach (var p in ultimos)
                if (p.UltimoCostoCentavos is { } costo and > 0)
                    resultado.TryAdd(p.VarianteId, costo / 100m);
        }
        return resultado;
    }

    /// <summary>Cada aviso del módulo con su tipo de alerta, el que la sucursal puede apagar.</summary>
    private static TipoAlerta Alerta(AvisoImpresiones tipo) => tipo switch
    {
        AvisoImpresiones.HojasFaltantes => TipoAlerta.HojasFaltantes,
        // Es dinero, no la impresora (2026-10-29): apagar los avisos de la impresora no lo apaga.
        AvisoImpresiones.CobradaDosVeces => TipoAlerta.CobradaDosVeces,
        // La impresora (tinta, caja de mantenimiento, sin responder) y lo que el módulo agregue sin su propio tipo.
        _ => TipoAlerta.Impresora,
    };
}
