using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Abrir un paquete en el POS con eleventa activo (terminar el puente, docs/propuestas/puente-terminacion.md, sección 4; PR 4):
/// el «Interruptor con eleventa» prendido abre la pantalla en el piloto, y lo abierto entra a la bandeja hacia eleventa
/// (<see cref="TipoEnvioEleventa.AperturaDePaquete"/>) en la misma transacción. Si al guardar ya no está prendido, no se guarda
/// y la pantalla ofrece prenderlo otra vez (<see cref="InterruptorApagado"/>, M8). Si a alguna de las dos variantes le falta el
/// alta en eleventa, se encola primero su alta y la apertura espera detrás. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class AbrirPaqueteConEleventa
{
    /// <summary>Lo que dice el candado con el interruptor sin prender.</summary>
    public const string Cerrado = TrastiendaEnElPiloto.InventarioEnEleventa
        + " Para abrir un paquete aquí, prende el interruptor con eleventa arriba de la pantalla (Alt+E).";

    /// <summary>Si el «Interruptor con eleventa» de esta instalación está prendido.</summary>
    public static bool Prendido(PosDbContext db) => db.ElInterruptor == EstadoDelInterruptor.Prendido;

    /// <summary>
    /// Por qué aquí no se abre un paquete, para la pantalla (sin tronar): vacío si se abre.
    /// </summary>
    public static async Task<string?> PorQueNoAsync(PosDbContext db, bool lecturaDeEleventa, bool escribe, CancellationToken ct = default)
    {
        if (!lecturaDeEleventa)
            return null;
        if (!escribe || db.Interruptor is not { DaDeAlta: true })
            return TrastiendaEnElPiloto.InventarioEnEleventa;
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is null)
            return IdentidadDeLaInstalacion.SinSucursal;
        return Prendido(db) ? null : Cerrado;
    }

    /// <summary>
    /// El candado de abrir un paquete: va después de revisar el permiso, que manda primero. Con el interruptor sin prender, y esta PC pudiendo
    /// prenderlo, es que se apagó a media captura (<see cref="InterruptorApagado"/>). Si pasa, lo que se guarde a continuación lo pide prendido
    /// (<see cref="PosDbContext.ConElInterruptor"/>): si se apaga antes de guardar, no se guarda.
    /// </summary>
    public static async Task RevisarAsync(PosDbContext db, bool lecturaDeEleventa, bool escribe, CancellationToken ct = default)
    {
        if (await PorQueNoAsync(db, lecturaDeEleventa, escribe, ct) is { } porque)
            throw porque == Cerrado && db.Interruptor is { } interruptor ? new InterruptorApagado(interruptor.NoSeGuardo()) : new InvalidOperationException(porque);
        if (lecturaDeEleventa)
            db.ConElInterruptor = true;
    }

    /// <summary>
    /// Pone la apertura en la bandeja hacia eleventa, sin guardar (lo guarda quien llama, en la misma transacción que la apertura).
    /// Si a alguna de las dos variantes le falta el producto de eleventa y esta PC da de alta, encola primero su alta
    /// (<see cref="BandejaDelCatalogo.EncolarAsync"/>). Regresa el envío.
    /// </summary>
    public static async Task<EnvioAEleventa> EncolarAsync(PosDbContext db, AperturaPaquete apertura, Variante origen, Variante destino,
        DateTime ahoraUtc, CancellationToken ct = default)
    {
        var deEleventa = await RecibirConEleventa.ProductosDeEleventaAsync(db, [origen.Id, destino.Id], ct);
        var sinAlta = new List<Guid>();
        if (!deEleventa.ContainsKey(origen.Id))
            sinAlta.Add(origen.Id);
        if (!deEleventa.ContainsKey(destino.Id))
            sinAlta.Add(destino.Id);
        if (sinAlta.Count > 0 && db.Interruptor is { DaDeAlta: true })
            await BandejaDelCatalogo.PonerAsync(db, sinAlta, ahoraUtc, ct);

        var marca = await MarcaAsync(db, ahoraUtc, origen.Id, destino.Id,
            deEleventa.TryGetValue(origen.Id, out var prodOrigen) ? prodOrigen : null,
            deEleventa.TryGetValue(destino.Id, out var prodDestino) ? prodDestino : null, ct);

        var envio = new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.AperturaDePaquete,
            AperturaPaqueteId = apertura.Id,
            CreadoUtc = ahoraUtc,
        };
        db.EnviosAEleventa.Add(envio);
        db.AperturasEnEleventa.Add(new AperturaEleventa
        {
            EnvioId = envio.Id,
            OrigenId = origen.Id,
            DestinoId = destino.Id,
            ProductoOrigenEleventa = deEleventa.TryGetValue(origen.Id, out var pO) ? pO : null,
            ProductoDestinoEleventa = deEleventa.TryGetValue(destino.Id, out var pD) ? pD : null,
            CantidadOrigen = apertura.Cantidad,
            CantidadDestino = apertura.CantidadDestino,
            MarcaUtc = marca,
        });
        return envio;
    }

    private static async Task<DateTime> MarcaAsync(PosDbContext db, DateTime ahoraUtc, Guid origenId, Guid destinoId,
        int? productoOrigen, int? productoDestino, CancellationToken ct)
    {
        var marca = AlSegundo(ahoraUtc);
        var hasta = marca.AddMinutes(10);
        var ocupadas = (await db.AperturasEnEleventa.AsNoTracking()
                .Where(a => a.MarcaUtc >= marca && a.MarcaUtc <= hasta
                    && (a.OrigenId == origenId || a.DestinoId == origenId || a.OrigenId == destinoId || a.DestinoId == destinoId
                        || (productoOrigen != null && (a.ProductoOrigenEleventa == productoOrigen || a.ProductoDestinoEleventa == productoOrigen))
                        || (productoDestino != null && (a.ProductoOrigenEleventa == productoDestino || a.ProductoDestinoEleventa == productoDestino))))
                .Select(a => a.MarcaUtc).ToListAsync(ct))
            .Concat(db.ChangeTracker.Entries<AperturaEleventa>().Select(e => e.Entity)
                .Where(a => a.OrigenId == origenId || a.DestinoId == origenId || a.OrigenId == destinoId || a.DestinoId == destinoId)
                .Select(a => a.MarcaUtc))
            .ToHashSet();
        while (ocupadas.Contains(marca))
            marca = marca.AddSeconds(1);
        return marca;
    }

    private static DateTime AlSegundo(DateTime hora) => new(hora.Ticks - hora.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
}
