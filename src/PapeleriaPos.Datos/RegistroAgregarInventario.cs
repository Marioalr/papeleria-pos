using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos;

/// <summary>
/// Inventario › «Agregar inventario», como en eleventa (2026-10-24): lo que llegó de un producto, cuántos y el costo de cada uno,
/// sin proveedor ni nota (<see cref="EntradaInventario"/>). En la tienda se usa todo el día, siempre de un producto a la vez;
/// «Recibir mercancía» (las compras de un proveedor, a ciegas y con su nota) sigue igual.
/// <list type="bullet">
/// <item>Todo en una transacción: la existencia y el costo promedio como los deja una compra (su movimiento del kardex con lo que
/// vale lo que entra, <see cref="RegistroInventario.AgregarAsync"/>: el promedio es lo que vale la existencia entre cuántos son),
/// el documento y la bitácora. La existencia nueva sube la versión de las existencias al guardar y llega a las cajas con su
/// aviso, como un ajuste.</item>
/// <item>Con el mismo Id (lo pone la caja), una sola vez: si se perdió la respuesta, otra vez regresa lo que ya se agregó.</item>
/// <item>Con el permiso «Agregar inventario» en «Puede». El costo lo ve y lo cambia quien ve los costos
/// (<see cref="RegistroCatalogo.VeCostosAsync"/>); los demás agregan al costo de ese momento, y si mandan uno se rechaza.</item>
/// <item>En el piloto con eleventa (<paramref name="lecturaDeEleventa"/>) no se hace: el inventario se lleva en eleventa
/// (<see cref="TrastiendaEnElPiloto"/>). El permiso va primero. Salvo con el «Interruptor con eleventa» prendido y el puente escribiendo
/// (<paramref name="aEleventa"/>): entonces se agrega como fuera del piloto y va a eleventa como su F4 (<see cref="RecibirConEleventa"/>).</item>
/// <item>No se deshace: lo equivocado se corrige con un ajuste, como en eleventa.</item>
/// </list>
/// </summary>
public sealed class RegistroAgregarInventario(PosDbContext db, bool lecturaDeEleventa = false, bool aEleventa = false)
{
    /// <summary>Cuántas trae «Lo agregado hoy», como mucho (en la tienda son unas 7 al día).</summary>
    public const int MaximoDelDia = 200;

    /// <summary>A quien manda un costo sin poder verlos.</summary>
    public const string SinPermisoDelCosto =
        "El costo de lo que llega lo cambia quien ve los costos («Compras: la nota y los costos» o «Ver costos, utilidad y margen»). "
        + "Sin escribirlo, entra al costo de ahora.";

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>El producto que se va a agregar: su existencia de ahora y, para quien ve los costos, su costo de ahora.</summary>
    public async Task<ProductoParaAgregarDto> ProductoAsync(Guid sucursalId, Guid varianteId, Guid usuarioId, CancellationToken ct = default)
    {
        await ExigirAsync(usuarioId, sucursalId, ct);
        var variante = await VarianteAsync(varianteId, ct);
        var conCostos = await new RegistroCatalogo(db).VeCostosAsync(usuarioId, ct);
        var existencia = await db.Existencias.AsNoTracking().SingleOrDefaultAsync(e => e.SucursalId == sucursalId && e.VarianteId == varianteId, ct)
            ?? new Existencia { SucursalId = sucursalId, VarianteId = varianteId };
        var (costo, promedio) = conCostos ? await CostoDeAhoraAsync(varianteId, existencia, ct) : (null, false);
        return new ProductoParaAgregarDto(variante.Id, ProductoConMarca(variante), string.IsNullOrWhiteSpace(variante.Descripcion) ? null : variante.Descripcion,
            RegistroEtiquetas.Codigo(variante), variante.UnidadBase, existencia.Cantidad.EnUnidades, costo is { } c ? Centavos(c) : null, promedio, conCostos);
    }

    /// <summary>
    /// Agrega lo que llegó: la existencia, el costo promedio (como una compra), su movimiento del kardex y la bitácora, todo junto.
    /// Con el mismo Id, regresa lo que ya se agregó.
    /// </summary>
    public async Task<AgregadoDto> AgregarAsync(SolicitudAgregarInventario s, CancellationToken ct = default)
    {
        await PuedeAsync(s.UsuarioId, s.SucursalId, ct);
        // La misma solicitud otra vez (se perdió la respuesta): ya está hecha. Con otro contenido, no es la misma: 409.
        if (await YaEstaAsync(s, ct) is { } hecha)
            return hecha;
        var (variante, conCostos) = await RevisarAsync(s, ct);

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Otra petición con el mismo Id pudo guardarla mientras esta esperaba su turno.
            if (await YaEstaAsync(s, ct) is { } guardada)
                return guardada;
            var (entrada, despues) = await AsentarAsync(s, variante, ct);
            await db.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);
            return new AgregadoDto(await DtoAsync(entrada, variante, conCostos, ct), despues.EnUnidades, YaEstaba: false);
        }
        catch
        {
            // Lo que se quedó a medias en el contexto no se guarda después por otro camino.
            db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>
    /// Quien manda tiene «Agregar inventario» en «Puede» y no es el piloto con eleventa (ahí el inventario se lleva allá). El
    /// permiso va primero. También lo pregunta el alta de un producto con lo que ya hay, antes de guardar nada.
    /// </summary>
    public async Task PuedeAsync(Guid usuarioId, Guid sucursalId, CancellationToken ct = default)
    {
        await ExigirAsync(usuarioId, sucursalId, ct);
        await RecibirConEleventa.RevisarAsync(db, lecturaDeEleventa, aEleventa, ct);
    }

    /// <summary>
    /// Productos › «Nuevo producto» con «¿Cuántas hay?» (terminar el puente, sección 3.4, PR 5): lo que ya hay de la variante que se acaba
    /// de dar de alta entra como un «Agregar inventario» aquí en el POS (las mismas revisiones, la entrada, el kardex y la bitácora), sin
    /// guardar y <b>sin encolar una recepción aparte</b>: al entrar el alta en eleventa, su existencia sale como <c>ExistenciaInicial</c>.
    /// Por eso se permite aunque el «Interruptor con eleventa» esté apagado (solo exige el permiso <see cref="ExigirAsync"/>).
    /// </summary>
    public async Task AlDarDeAltaAsync(SolicitudAgregarInventario s, CancellationToken ct = default)
    {
        var (variante, _) = await RevisarAsync(s, ct);
        await AsentarAsync(s, variante, encolarRecepcion: false, ct);
    }

    /// <summary>
    /// Lo que se revisa antes de agregar: el costo (solo quien ve los costos, y en su rango), la cantidad (más de cero, hasta el
    /// tope, en piezas enteras si se cuenta por pieza) y que el producto lleve inventario. Regresa la variante y si ve los costos.
    /// </summary>
    private async Task<(Variante Variante, bool ConCostos)> RevisarAsync(SolicitudAgregarInventario s, CancellationToken ct)
    {
        var conCostos = await new RegistroCatalogo(db).VeCostosAsync(s.UsuarioId, ct);
        if (s.CostoUnitarioCentavos is not null && !conCostos)
            throw new PermisoRequerido(AccionControlada.VerUtilidad, NivelPermiso.NoPermitido, SinPermisoDelCosto);
        if (s.CostoUnitarioCentavos is < 0 or > EntradaInventario.CostoMaximoCentavos)
            throw new ArgumentException($"Revisa el costo de cada uno: va de $0.00 a {AlertasTelegram.Dinero(EntradaInventario.CostoMaximoCentavos)}.");
        var cantidad = new Cantidad(s.CantidadMilesimas);
        if (!cantidad.EsPositiva)
            throw new ArgumentException("Escribe cuántos llegaron: más de cero.");
        if (cantidad > Cantidad.Piezas(EntradaInventario.CantidadMaxima))
            throw new ArgumentException($"De una vez se agregan hasta {EntradaInventario.CantidadMaxima.ToString("N0", Formato)}: revisa cuántos llegaron.");
        var variante = await VarianteAsync(s.VarianteId, ct);
        if (!variante.AdmiteCantidad(cantidad))
            throw new ArgumentException($"«{RegistroCompras.Nombre(variante)}» se cuenta en piezas enteras.");
        return (variante, conCostos);
    }

    /// <summary>
    /// La entrada, como la deja una compra: el movimiento del kardex con lo que vale lo que entra (la existencia lo suma y ahí sale
    /// el promedio), el documento y la bitácora. Sin guardar. Regresa la entrada y la existencia que queda.
    /// </summary>
    private async Task<(EntradaInventario Entrada, Cantidad Despues)> AsentarAsync(SolicitudAgregarInventario s, Variante variante, CancellationToken ct) =>
        await AsentarAsync(s, variante, encolarRecepcion: true, ct);

    private async Task<(EntradaInventario Entrada, Cantidad Despues)> AsentarAsync(SolicitudAgregarInventario s, Variante variante, bool encolarRecepcion, CancellationToken ct)
    {
        var cantidad = new Cantidad(s.CantidadMilesimas);
        var inventario = new RegistroInventario(db);
        var antes = await inventario.ExistenciaAsync(s.SucursalId, variante.Id, ct);
        var cantidadAntes = antes.Cantidad;
        var (costoDeAhora, _) = await CostoDeAhoraAsync(variante.Id, antes, ct);
        var costoUnitario = s.CostoUnitarioCentavos ?? costoDeAhora ?? 0m;
        var ahora = Ahora;
        var entrada = new EntradaInventario
        {
            Id = s.Id, SucursalId = s.SucursalId, VarianteId = variante.Id, Cantidad = cantidad, CostoUnitarioCentavos = Centavos(costoUnitario),
            CostoCentavos = (long)Math.Round(costoUnitario * cantidad.Milesimas / Cantidad.Escala, MidpointRounding.AwayFromZero),
            CostoEscrito = s.CostoUnitarioCentavos is not null, UsuarioId = s.UsuarioId, FechaUtc = ahora,
        };
        await inventario.AgregarAsync(Kardex.Entrada(s.SucursalId, variante, TipoMovimiento.AgregarInventario, cantidad, entrada.CostoCentavos, ahora,
            documentoTipo: nameof(EntradaInventario), documentoId: entrada.Id), ct);
        db.EntradasInventario.Add(entrada);
        // En el piloto, con el interruptor con eleventa prendido (ya revisado en PuedeAsync): va también a eleventa, como su F4.
        // En el alta de un producto nuevo (encolarRecepcion == false), no va como recepción: sale como ExistenciaInicial al entrar el alta.
        if (lecturaDeEleventa && encolarRecepcion)
            await RecibirConEleventa.EncolarAsync(db, null, entrada.Id, [new(variante, cantidad, entrada.CostoCentavos, entrada.CostoEscrito)], ahora, ct);
        var despues = await db.Existencias.FindAsync([s.SucursalId, variante.Id], ct)
            ?? throw new InvalidOperationException("La existencia no quedó guardada.");
        new ServicioControl(db).Registrar(s.SucursalId, s.CajaId, s.UsuarioId, AccionControlada.AgregarInventario,
            Detalle(RegistroCompras.Nombre(variante), cantidad, cantidadAntes, despues.Cantidad, costoDeAhora, despues.CostoPromedio), entrada.CostoCentavos);
        return (entrada, despues.Cantidad);
    }

    /// <summary>Lo agregado hoy (en la hora de México) en la sucursal, de lo más reciente a lo más viejo; el costo, solo para quien lo ve.</summary>
    public async Task<AgregadoHoyDto> HoyAsync(Guid sucursalId, Guid usuarioId, CancellationToken ct = default)
    {
        await ExigirAsync(usuarioId, sucursalId, ct);
        var conCostos = await new RegistroCatalogo(db).VeCostosAsync(usuarioId, ct);
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(Ahora));
        var (desde, hasta) = (HoraMexico.AUtc(hoy.ToDateTime(TimeOnly.MinValue)), HoraMexico.AUtc(hoy.AddDays(1).ToDateTime(TimeOnly.MinValue)));
        var entradas = await db.EntradasInventario.AsNoTracking()
            .Where(e => e.SucursalId == sucursalId && e.FechaUtc >= desde && e.FechaUtc < hasta)
            .OrderByDescending(e => e.FechaUtc).ThenByDescending(e => e.Id).Take(MaximoDelDia).ToListAsync(ct);
        var variantes = await new RegistroEtiquetas(db).VariantesAsync(entradas.Select(e => e.VarianteId).Distinct(), tracking: false, ct);
        var usuarios = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return new AgregadoHoyDto(entradas.Select(e => Dto(e, variantes.GetValueOrDefault(e.VarianteId), usuarios, conCostos)).ToList(), conCostos);
    }

    // ── Apoyo ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Quien agrega tiene «Agregar inventario» en «Puede» (no se autoriza: o puede o no puede). Si no, el error dice quién lo tiene.
    /// </summary>
    internal async Task ExigirAsync(Guid usuarioId, Guid sucursalId, CancellationToken ct)
    {
        var control = new ServicioControl(db);
        if ((await control.EvaluarAsync(usuarioId, sucursalId, AccionControlada.AgregarInventario, ct: ct)).Nivel == NivelPermiso.Permitido)
            return;
        throw new PermisoRequerido(AccionControlada.AgregarInventario, NivelPermiso.NoPermitido,
            Permisos.QuienLoHace(AccionControlada.AgregarInventario, await control.QuienesPuedenAsync(sucursalId, AccionControlada.AgregarInventario, ct)));
    }

    /// <summary>
    /// La que ya se guardó con el Id de <paramref name="s"/>, como se regresa (con la existencia de ahora); vacía si no hay. Si
    /// con ese Id se guardó otra cosa (otro producto, otra cantidad, otro costo, otra sucursal o quien la mandó), no es un
    /// reintento: <see cref="SolicitudDistinta"/> (revisión del PR #138).
    /// </summary>
    private async Task<AgregadoDto?> YaEstaAsync(SolicitudAgregarInventario s, CancellationToken ct)
    {
        if (await db.EntradasInventario.AsNoTracking().SingleOrDefaultAsync(e => e.Id == s.Id, ct) is not { } entrada)
            return null;
        // Como esté ahora el producto (aunque ya no lleve inventario): lo agregado ya está, y se regresa igual.
        var variante = (await new RegistroEtiquetas(db).VariantesAsync([entrada.VarianteId], tracking: false, ct)).GetValueOrDefault(entrada.VarianteId);
        if (!EsLaMisma(entrada, s))
            throw new SolicitudDistinta(
                $"Esto ya se había mandado con otro producto o con otra cantidad (+{entrada.Cantidad} «{(variante is null ? "?" : RegistroCompras.Nombre(variante))}»): "
                + "no se agregó nada. Escanea el producto y vuelve a escribir cuántos llegaron.");
        var existencia = await db.Existencias.AsNoTracking().Where(e => e.SucursalId == entrada.SucursalId && e.VarianteId == entrada.VarianteId)
            .Select(e => (Cantidad?)e.Cantidad).SingleOrDefaultAsync(ct) ?? Cantidad.Cero;
        return new AgregadoDto(await DtoAsync(entrada, variante, await new RegistroCatalogo(db).VeCostosAsync(s.UsuarioId, ct), ct), existencia.EnUnidades,
            YaEstaba: true);
    }

    /// <summary>Si lo guardado con ese Id es lo mismo que se pide otra vez: el mismo producto, cuántos, el costo escrito, la sucursal y quién.</summary>
    private static bool EsLaMisma(EntradaInventario entrada, SolicitudAgregarInventario s) =>
        entrada.SucursalId == s.SucursalId && entrada.VarianteId == s.VarianteId && entrada.Cantidad.Milesimas == s.CantidadMilesimas
        && entrada.UsuarioId == s.UsuarioId
        && (s.CostoUnitarioCentavos is { } costo ? entrada.CostoEscrito && entrada.CostoUnitarioCentavos == costo : !entrada.CostoEscrito);

    /// <summary>
    /// El costo de cada uno de ahora, en centavos por unidad base y sin redondear: el promedio de lo que hay (lo que vale su
    /// existencia entre cuántos son); sin existencia (o sin costo en ella), su último costo, el mismo de todo el POS
    /// (<see cref="UltimosCostos"/>: el de un proveedor o el de lo último agregado con costo, el más reciente). Vacío si nunca tuvo
    /// costo: lo agregado a $0 porque no se conocía ninguno no cuenta.
    /// </summary>
    private async Task<(decimal? Costo, bool Promedio)> CostoDeAhoraAsync(Guid varianteId, Existencia existencia, CancellationToken ct)
    {
        if (existencia.CostoPromedio is { } promedio && promedio > 0)
            return (promedio, true);
        return (await UltimosCostos.DeAsync(db, varianteId, ct), false);
    }

    /// <summary>
    /// Lo que queda en la bitácora: quién (la bitácora lo lleva), qué, cuántos y cómo quedó la existencia; y si cambió el costo, de
    /// cuánto a cuánto (el de ahora contra el promedio que dejó, al centavo; sin costo antes, cuenta como $0).
    /// </summary>
    private static string Detalle(string nombre, Cantidad cantidad, Cantidad antes, Cantidad despues, decimal? costoAntes, decimal? costoDespues)
    {
        var detalle = $"Agregó {cantidad} «{nombre}» (había {antes}, quedan {despues})";
        var (de, a) = (costoAntes is { } x ? Centavos(x) : (long?)null, costoDespues is { } y ? Centavos(y) : (long?)null);
        if (a is { } nuevo && nuevo != (de ?? 0))
            detalle += $". Costo: {(de is { } viejo ? AlertasTelegram.Dinero(viejo) : "sin costo")} → {AlertasTelegram.Dinero(nuevo)}";
        return detalle;
    }

    private async Task<EntradaInventarioDto> DtoAsync(EntradaInventario e, Variante? variante, bool conCostos, CancellationToken ct) =>
        Dto(e, variante, await db.Usuarios.AsNoTracking().Where(u => u.Id == e.UsuarioId).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct), conCostos);

    private static EntradaInventarioDto Dto(EntradaInventario e, Variante? v, Dictionary<Guid, string> usuarios, bool conCostos) =>
        new(e.Id, HoraMexico.ALocal(e.FechaUtc), e.VarianteId, v is null ? "?" : RegistroCompras.Nombre(v), v is null ? null : RegistroEtiquetas.Codigo(v),
            v?.UnidadBase ?? UnidadBase.Pieza, e.Cantidad.EnUnidades, usuarios.GetValueOrDefault(e.UsuarioId, "?"), conCostos ? e.CostoUnitarioCentavos : null);

    /// <summary>La variante con su producto, su marca y sus códigos; solo lo que lleva inventario.</summary>
    private async Task<Variante> VarianteAsync(Guid varianteId, CancellationToken ct)
    {
        var variante = (await new RegistroEtiquetas(db).VariantesAsync([varianteId], tracking: false, ct)).GetValueOrDefault(varianteId)
            ?? throw new InvalidOperationException("El producto ya no existe.");
        if (!variante.Producto!.LlevaInventario)
            throw new InvalidOperationException($"«{RegistroCompras.Nombre(variante)}» es un servicio: no lleva inventario.");
        return variante;
    }

    /// <summary>El producto con su marca, sin la variante: «Cuaderno profesional Scribe».</summary>
    private static string ProductoConMarca(Variante v) =>
        string.Join(" ", new[] { v.Producto?.Nombre, v.Producto?.Marca?.Nombre }.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static long Centavos(decimal centavos) => (long)Math.Round(centavos, MidpointRounding.AwayFromZero);

    private static readonly System.Globalization.CultureInfo Formato = System.Globalization.CultureInfo.GetCultureInfo("es-MX");
}
