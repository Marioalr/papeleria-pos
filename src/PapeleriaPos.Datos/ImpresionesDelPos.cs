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
