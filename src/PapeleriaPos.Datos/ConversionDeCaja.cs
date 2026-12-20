using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos;

/// <summary>Lo que resulta de convertir una caja (presentación) en producto propio para eleventa.</summary>
public sealed record CajaConvertida(Variante Variante, Presentacion PresentacionBase, int CajasCerradasMovidas, int BorradoresActualizados,
    bool QuedoEnNegativo);

/// <summary>
/// Convierte una presentación (caja/paquete) de una pieza en su propia variante para que eleventa lleve su existencia aparte
/// (terminar el puente, docs/propuestas/puente-terminacion.md, sección 4, M4; PR 5):
/// <list type="bullet">
/// <item>La caja vieja no se borra: queda oculta (<see cref="Presentacion.Activa"/> = <c>false</c>) conservando su historia.</item>
/// <item>La variante nueva se lleva los códigos de la caja, sus ligas con proveedores y su precio (o el precio capturado si no tenía).</item>
/// <item>Si había cajas cerradas (<paramref name="cajasCerradas"/> &gt; 0), pasan de piezas a paquetes en los dos lados usando
/// el mismo envío de «Abrir un paquete» al revés (<see cref="AbrirPaqueteConEleventa"/>).</item>
/// <item>Los demás borradores de factura con renglones emparejados a la caja vieja pasan a la variante nueva.</item>
/// </list>
/// </summary>
public sealed class ConversionDeCaja(PosDbContext db, bool lecturaDeEleventa = false, bool escribeAEleventa = false)
{
    public async Task<CajaConvertida> ConvertirAsync(
        Guid usuarioId,
        Guid sucursalId,
        Guid presentacionId,
        string? nombreEnEleventa,
        long? precioCentavos,
        int cajasCerradas,
        CancellationToken ct = default)
    {
        if (cajasCerradas < 0)
            throw new ArgumentException("Las cajas cerradas no pueden ser negativas.");

        var caja = await db.Presentaciones
            .Include(p => p.Codigos)
            .Include(p => p.Variante).ThenInclude(v => v!.Producto).ThenInclude(p => p!.Marca)
            .SingleOrDefaultAsync(p => p.Id == presentacionId, ct)
            ?? throw new InvalidOperationException("La presentación ya no existe.");

        if (caja.EsBase)
            throw new InvalidOperationException($"«{caja.Nombre}» es la presentación base: no se convierte en otro producto.");
        if (!caja.Activa)
            throw new InvalidOperationException($"«{caja.Nombre}» ya se convirtió en producto propio.");

        var pieza = caja.Variante ?? throw new InvalidOperationException("La presentación no tiene variante.");
        var producto = pieza.Producto ?? throw new InvalidOperationException("La variante no tiene producto.");
        if (producto.Tipo != TipoProducto.Mercancia)
            throw new InvalidOperationException("Solo la mercancía se convierte en producto propio en eleventa.");

        var descripcion = string.IsNullOrWhiteSpace(pieza.Descripcion)
            ? caja.Nombre
            : $"{pieza.Descripcion} ({caja.Nombre})";
        // Al pasar de una variante a dos en el mismo producto, la pieza necesita su propia descripción para que la ficha se pueda guardar después.
        if (string.IsNullOrWhiteSpace(pieza.Descripcion))
            pieza.Descripcion = "Pieza";
        var nombreEleventaLimpio = string.IsNullOrWhiteSpace(nombreEnEleventa)
            ? NombresConEleventa.DeAqui(producto.Nombre, descripcion)
            : nombreEnEleventa.Trim();
        if (nombreEleventaLimpio.Length > 255)
            throw new ArgumentException($"El nombre en eleventa de «{nombreEleventaLimpio}» es de más de 255 letras.");
        if (nombreEleventaLimpio.Any(char.IsControl))
            throw new ArgumentException("El nombre en eleventa tiene caracteres que eleventa no guarda.");

        // Precio de la caja propia (si tenía); si no, es obligatorio capturarlo para no dejar el alta atorada por falta de precio.
        var precioCaja = await db.Precios.AsNoTracking()
            .Where(p => p.VarianteId == pieza.Id && p.PresentacionId == caja.Id && p.SucursalId == null && p.CantidadMinima == Cantidad.Piezas(1))
            .Select(p => (long?)p.PrecioCentavos)
            .FirstOrDefaultAsync(ct) ?? precioCentavos;
        if (precioCaja is null || precioCaja <= 0)
            throw new ArgumentException($"Escribe el precio de «{caja.Nombre}»: la caja no tenía precio propio.");

        var ahora = db.Reloj.GetUtcNow().UtcDateTime;
        var nuevaVariante = new Variante
        {
            ProductoId = producto.Id,
            Descripcion = descripcion,
            UnidadBase = UnidadBase.Pieza,
            Activa = true,
            NombreEnEleventa = nombreEleventaLimpio,
        };
        var nuevaBase = new Presentacion
        {
            VarianteId = nuevaVariante.Id,
            Nombre = caja.Nombre,
            Factor = Cantidad.Piezas(1),
            EsBase = true,
            Activa = true,
        };
        nuevaVariante.Presentaciones.Add(nuevaBase);
        db.Variantes.Add(nuevaVariante);
        db.Presentaciones.Add(nuevaBase);

        // Mover los códigos de la caja a la variante nueva.
        foreach (var codigo in caja.Codigos.ToList())
            codigo.PresentacionId = nuevaBase.Id;

        // Mover sus ligas con proveedores.
        var ligas = await db.LigasProveedor.Where(l => l.PresentacionId == caja.Id).ToListAsync(ct);
        foreach (var liga in ligas)
            liga.PresentacionId = nuevaBase.Id;

        // Precio de menudeo en la variante nueva.
        db.Precios.Add(new Precio
        {
            VarianteId = nuevaVariante.Id,
            PresentacionId = null,
            SucursalId = null,
            CantidadMinima = Cantidad.Piezas(1),
            PrecioCentavos = precioCaja.Value,
        });

        // Ocultar la presentación vieja (conserva su historia).
        caja.Activa = false;

        // Pasar los borradores de factura que apuntaban a la caja oculta hacia la variante nueva.
        var borradores = await (from r in db.ComprasRenglones
                                join c in db.Compras on r.CompraId equals c.Id
                                where (c.Estado == EstadoCompra.Recibiendo || c.Estado == EstadoCompra.PorCostear) && r.PresentacionId == caja.Id
                                select r).ToListAsync(ct);
        foreach (var r in borradores)
        {
            r.VarianteId = nuevaVariante.Id;
            r.PresentacionId = nuevaBase.Id;
        }

        // Si había cajas cerradas, pasan de piezas a paquetes en los dos lados (apertura al revés).
        var quedoEnNegativo = false;
        if (cajasCerradas > 0)
        {
            var cantidadPaquetes = Cantidad.Piezas(cajasCerradas);
            var cantidadPiezas = new Cantidad(caja.Factor.Milesimas * cajasCerradas);
            var inventario = new RegistroInventario(db);
            var existenciaPieza = await inventario.ExistenciaAsync(sucursalId, pieza.Id, ct);
            quedoEnNegativo = existenciaPieza.Cantidad < cantidadPiezas;
            var costo = existenciaPieza.CostoPromedio is { } promedio
                ? (long)Math.Round(promedio * cantidadPiezas.Milesimas / Cantidad.Escala, MidpointRounding.AwayFromZero)
                : 0;
            var aperturaId = Ids.Nuevo();
            await inventario.AgregarAsync(Kardex.Salida(sucursalId, pieza, TipoMovimiento.AperturaPaquete, cantidadPiezas, existenciaPieza, costo, ahora,
                documentoTipo: nameof(AperturaPaquete), documentoId: aperturaId), ct);
            await inventario.AgregarAsync(Kardex.Entrada(sucursalId, nuevaVariante, TipoMovimiento.AperturaPaquete, cantidadPaquetes, costo, ahora,
                documentoTipo: nameof(AperturaPaquete), documentoId: aperturaId), ct);
            var apertura = new AperturaPaquete
            {
                Id = aperturaId,
                SucursalId = sucursalId,
                OrigenId = pieza.Id,
                Cantidad = cantidadPiezas,
                DestinoId = nuevaVariante.Id,
                CantidadDestino = cantidadPaquetes,
                CostoCentavos = costo,
                UsuarioId = usuarioId,
                FechaUtc = ahora,
            };
            db.AperturasPaquete.Add(apertura);
            if (lecturaDeEleventa && escribeAEleventa)
                await AbrirPaqueteConEleventa.EncolarAsync(db, apertura, pieza, nuevaVariante, ahora, ct);
        }

        new ServicioControl(db).Registrar(sucursalId, null, usuarioId, AccionControlada.EditarCatalogo,
            $"Convirtió «{caja.Nombre}» de «{RegistroCompras.Nombre(pieza)}» en producto propio"
            + (cajasCerradas > 0 ? $" ({cajasCerradas} {(cajasCerradas == 1 ? "caja cerrada" : "cajas cerradas")})" : ""));

        await db.SaveChangesAsync(ct);
        return new CajaConvertida(nuevaVariante, nuevaBase, cajasCerradas, borradores.Count, quedoEnNegativo);
    }
}
