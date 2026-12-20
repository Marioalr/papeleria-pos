using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos;

/// <summary>
/// Abrir paquete (docs/fase-2-inventario.md, entrega 2, parte 3): cuando el paquete y la pieza son productos distintos
/// (como vienen de eleventa), sale el paquete a su costo y entran las piezas con ese mismo costo. Sin existencia del
/// paquete también se puede (se vende sin existencia): sale a su último costo. En el piloto con eleventa
/// (<paramref name="lecturaDeEleventa"/>) se abre con el «Interruptor con eleventa» prendido (<see cref="AbrirPaqueteConEleventa"/>):
/// va a eleventa como dos ajustes en una sola transacción (baja el paquete y suben las piezas).
/// </summary>
public sealed class RegistroAperturas(PosDbContext db, bool lecturaDeEleventa = false, bool escribeAEleventa = false)
{
    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    public async Task<AperturaDto> AbrirAsync(SolicitudAbrirPaquete s, CancellationToken ct = default)
    {
        await new ServicioControl(db).ExigirAsync(s.UsuarioId, s.SucursalId, AccionControlada.AbrirPaquete, "No tienes permiso para abrir paquetes.", ct);
        await AbrirPaqueteConEleventa.RevisarAsync(db, lecturaDeEleventa, escribeAEleventa, ct);
        var idPedido = s.Id is { } pedido && pedido != Guid.Empty ? pedido : (Guid?)null;
        // La misma solicitud otra vez (se perdió la respuesta): ya está hecha. Con otro contenido, no es la misma: 409 (A13-04).
        if (idPedido is { } idAntes && await YaEstaAsync(s, idAntes, ct) is { } hecha)
            return hecha;
        if (s.OrigenId == s.DestinoId)
            throw new ArgumentException("El paquete y lo que trae son productos distintos.");
        var origen = await VarianteAsync(s.OrigenId, ct);
        var destino = await VarianteAsync(s.DestinoId, ct);
        var (cantidad, cantidadDestino) = (new Cantidad(s.CantidadMilesimas), new Cantidad(s.CantidadDestinoMilesimas));
        if (!cantidad.EsPositiva || !cantidadDestino.EsPositiva)
            throw new ArgumentException("Escribe cuántos paquetes se abren y cuántas piezas traen.");
        if (!origen.AdmiteCantidad(cantidad) || !destino.AdmiteCantidad(cantidadDestino))
            throw new ArgumentException("Las piezas se cuentan enteras.");

        // Desde aquí, con el candado de escritura (revisión del PR #138): la existencia que se lee es la que se escribe; lo que se
        // agregue o se venda mientras tanto espera, en lugar de perderse.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Otra petición con el mismo Id pudo guardarla mientras esta esperaba su turno.
            if (idPedido is { } idDentro && await YaEstaAsync(s, idDentro, ct) is { } guardada)
                return guardada;
            var ahora = Ahora;
            var inventario = new RegistroInventario(db);
            var id = idPedido ?? Ids.Nuevo();
            var salida = Kardex.Salida(s.SucursalId, origen, TipoMovimiento.AperturaPaquete, cantidad, await inventario.ExistenciaAsync(s.SucursalId, origen.Id, ct),
                await new RegistroCaja(db).UltimoCostoAsync(origen.Id, ct), ahora, documentoTipo: nameof(AperturaPaquete), documentoId: id);
            var costo = -salida.CostoCentavos;
            await inventario.AgregarAsync(salida, ct);
            await inventario.AgregarAsync(Kardex.Entrada(s.SucursalId, destino, TipoMovimiento.AperturaPaquete, cantidadDestino, costo, ahora,
                documentoTipo: nameof(AperturaPaquete), documentoId: id), ct);
            var apertura = new AperturaPaquete
            {
                Id = id, SucursalId = s.SucursalId, OrigenId = origen.Id, Cantidad = cantidad, DestinoId = destino.Id, CantidadDestino = cantidadDestino,
                CostoCentavos = costo, UsuarioId = s.UsuarioId, FechaUtc = ahora,
            };
            db.AperturasPaquete.Add(apertura);
            if (lecturaDeEleventa && escribeAEleventa)
                await AbrirPaqueteConEleventa.EncolarAsync(db, apertura, origen, destino, ahora, ct);
            new ServicioControl(db).Registrar(s.SucursalId, null, s.UsuarioId, AccionControlada.AbrirPaquete,
                $"Abrió {cantidad} «{RegistroCompras.Nombre(origen)}» en {cantidadDestino} «{RegistroCompras.Nombre(destino)}»", costo);
            await db.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);
            return await DtoAsync(apertura, ct);
        }
        catch
        {
            // Lo que se quedó a medias en el contexto no se guarda después por otro camino.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// La que ya se guardó con el Id de <paramref name="s"/>; vacía si no hay. Si con ese Id se guardó otra cosa, no es un
    /// reintento: <see cref="SolicitudDistinta"/> (409).
    /// </summary>
    private async Task<AperturaDto?> YaEstaAsync(SolicitudAbrirPaquete s, Guid id, CancellationToken ct)
    {
        if (await db.AperturasPaquete.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) is not { } apertura)
            return null;
        if (!EsLaMisma(apertura, s))
            throw new SolicitudDistinta("Ese intento de abrir un paquete ya se había guardado con otros datos: no se abrió nada.");
        return await DtoAsync(apertura, ct);
    }

    private static bool EsLaMisma(AperturaPaquete a, SolicitudAbrirPaquete s) =>
        a.SucursalId == s.SucursalId && a.OrigenId == s.OrigenId && a.Cantidad.Milesimas == s.CantidadMilesimas
        && a.DestinoId == s.DestinoId && a.CantidadDestino.Milesimas == s.CantidadDestinoMilesimas && a.UsuarioId == s.UsuarioId;

    private async Task<AperturaDto> DtoAsync(AperturaPaquete a, CancellationToken ct)
    {
        var ids = new[] { a.OrigenId, a.DestinoId }.Distinct().ToList();
        var nombres = (await db.Variantes.AsNoTracking().Include(v => v.Producto).ThenInclude(p => p!.Marca).Where(v => ids.Contains(v.Id)).ToListAsync(ct))
            .ToDictionary(v => v.Id, RegistroCompras.Nombre);
        var usuario = await db.Usuarios.AsNoTracking().Where(u => u.Id == a.UsuarioId).Select(u => u.Nombre).SingleOrDefaultAsync(ct) ?? "?";
        return new AperturaDto(HoraMexico.ALocal(a.FechaUtc), nombres.GetValueOrDefault(a.OrigenId, "?"), a.Cantidad.EnUnidades,
            nombres.GetValueOrDefault(a.DestinoId, "?"), a.CantidadDestino.EnUnidades, usuario);
    }

    public async Task<List<AperturaDto>> RecientesAsync(Guid sucursalId, int maximo = 30, CancellationToken ct = default)
    {
        var aperturas = await db.AperturasPaquete.AsNoTracking().Where(a => a.SucursalId == sucursalId)
            .OrderByDescending(a => a.FechaUtc).Take(maximo).ToListAsync(ct);
        var ids = aperturas.SelectMany(a => new[] { a.OrigenId, a.DestinoId }).Distinct().ToList();
        var nombres = (await db.Variantes.AsNoTracking().Include(v => v.Producto).ThenInclude(p => p!.Marca).Where(v => ids.Contains(v.Id)).ToListAsync(ct))
            .ToDictionary(v => v.Id, RegistroCompras.Nombre);
        var usuarios = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return aperturas.Select(a => new AperturaDto(HoraMexico.ALocal(a.FechaUtc), nombres.GetValueOrDefault(a.OrigenId, "?"), a.Cantidad.EnUnidades,
            nombres.GetValueOrDefault(a.DestinoId, "?"), a.CantidadDestino.EnUnidades, usuarios.GetValueOrDefault(a.UsuarioId, "?"))).ToList();
    }

    /// <summary>La última vez que se abrió ese paquete, para proponer lo mismo.</summary>
    public async Task<UltimaAperturaDto?> UltimaAsync(Guid origenId, CancellationToken ct = default)
    {
        var ultima = await db.AperturasPaquete.AsNoTracking().Where(a => a.OrigenId == origenId).OrderByDescending(a => a.FechaUtc).FirstOrDefaultAsync(ct);
        if (ultima is null || await db.Variantes.AsNoTracking().Include(v => v.Producto).ThenInclude(p => p!.Marca)
                .SingleOrDefaultAsync(v => v.Id == ultima.DestinoId && v.Activa, ct) is not { } destino)
            return null;
        return new UltimaAperturaDto(destino.Id, RegistroCompras.Nombre(destino), ultima.CantidadDestino.EnUnidades / ultima.Cantidad.EnUnidades);
    }

    private async Task<Variante> VarianteAsync(Guid id, CancellationToken ct)
    {
        var variante = await db.Variantes.Include(v => v.Producto).ThenInclude(p => p!.Marca).SingleOrDefaultAsync(v => v.Id == id, ct)
            ?? throw new InvalidOperationException("El producto ya no existe.");
        if (!variante.Producto!.LlevaInventario)
            throw new InvalidOperationException($"«{RegistroCompras.Nombre(variante)}» es un servicio: no lleva inventario.");
        return variante;
    }
}
