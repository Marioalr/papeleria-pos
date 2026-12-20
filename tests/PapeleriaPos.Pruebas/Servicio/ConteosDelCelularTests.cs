using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Mandar un conteo del celular a una caja (docs/celular-como-caja.md, «Mandar un conteo a una caja»; dueño, 2026-11-22): el celular
/// manda la lista con lo que hay de cada producto; solo llega a una caja con un turno abierto de quien tiene «Conteo completo de un
/// departamento», y ahí se acepta (tal cual o con cambios) o se rechaza. Al aceptarla, lo contado reemplaza la existencia de cuando
/// se contó y lo vendido después sigue contando; lo más nuevo gana. En el piloto con eleventa (2026-11-27) también llega, pero
/// aceptarla no cambia existencias ni le escribe a eleventa: se compara contra lo que dice eleventa en ese momento, queda la lista de
/// diferencias «por capturar en eleventa» (con su Excel) y se cierra con «Ya lo capturé en eleventa».
/// </summary>
public sealed class ConteosDelCelularTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<ErrorDto> Error(HttpResponseMessage r, HttpStatusCode estado)
    {
        Assert.True(estado == r.StatusCode, $"{r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<ErrorDto>())!;
    }

    /// <summary>Un producto: la pieza con su código y, si se pide, su caja de 12 con el suyo.</summary>
    private sealed record Producto(Guid VarianteId, Guid Pieza, Guid? Caja, string Codigo, string? CodigoCaja, string Nombre);

    /// <summary>
    /// La tienda: la caja principal, la Caja 2 con un turno abierto del encargado (que puede aceptar conteos) y su llave, y el celular
    /// dado de alta con la suya.
    /// </summary>
    private sealed record Tienda(ServicioDePrueba Servicio, HttpClient Principal, CajaDto Caja1, HttpClient Caja2, CajaDto Caja2Dto, TurnoDto Turno2,
        HttpClient Celular, Guid CelularId, Guid SucursalId, SesionDto Encargado, SesionDto Cajero) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await Servicio.DisposeAsync();

        public string Ruta(string que) => $"api/cajas/{CelularId}/{que}";

        public string DeLaCaja2(string que) => $"api/cajas/{Caja2Dto.Id}/{que}";
    }

    /// <summary>La misma tienda en el piloto con eleventa (su lectura prendida), con una lectura de mentiras en lugar de eleventa.</summary>
    private static Task<Tienda> PilotoAsync(LecturaDePrueba lectura) =>
        TiendaAsync(lectura, ("Eleventa:Activo", "true"));

    private static Task<Tienda> TiendaAsync(params (string, string)[] ajustes) => TiendaAsync(null, ajustes);

    /// <summary>
    /// Lo más viejo que estas pruebas anotan y luego leen con su hora («contado a las…», «contada a las…»): 5 minutos. El servicio dice
    /// «el dd/MM a las…» de lo que no es de hoy; por eso cada prueba empieza por lo menos ese rato después de la medianoche de México (y lejos de
    /// la siguiente). No más de <see cref="LejosDeLaMedianoche.AtrasMaximo"/>.
    /// </summary>
    private static readonly TimeSpan HaceUnRato = TimeSpan.FromMinutes(5);

    private static async Task<Tienda> TiendaAsync(LecturaDePrueba? lectura, params (string, string)[] ajustes)
    {
        await LejosDeLaMedianoche.HoyAsync(HaceUnRato);
        var servicio = lectura is null
            ? await ServicioDePrueba.CrearAsync(ajustes)
            : await ServicioDePrueba.CrearAsync(s => s.AddSingleton<PapeleriaPos.Servicio.ILecturaFresca>(lectura), ajustes);
        var principal = servicio.Fabrica.CreateClient();
        var caja1 = (await principal.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var cajero = await Leer<SesionDto>(await principal.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var alta2 = await Leer<AltaCajaDto>(await principal.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja1.SucursalId, null, "Caja 2", "B", "PC-2")));
        var caja2 = servicio.Fabrica.CreateClient();
        caja2.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta2.Llave);
        var turno = await Leer<TurnoDto>(await caja2.PostAsJsonAsync("api/turnos", new SolicitudTurno(alta2.Caja.Id, encargado.UsuarioId, 0)));

        var celular = servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await celular.PostAsJsonAsync("api/alta?tipo=celular",
            new SolicitudAltaCaja("dueno", "3333", caja1.SucursalId, null, "Celular de Luis", "CEL", "Pixel 8")));
        celular.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        return new Tienda(servicio, principal, caja1, caja2, alta2.Caja, turno, celular, alta.Caja.Id, caja1.SucursalId, encargado, cajero);
    }

    /// <summary>
    /// Un producto nuevo por pieza (con su caja de 12, si se pide) y <paramref name="existencia"/> piezas de inventario inicial de hace
    /// una hora.
    /// </summary>
    private static async Task<Producto> ProductoAsync(Tienda t, string nombre, int existencia, bool conCaja = false, TipoProducto tipo = TipoProducto.Mercancia)
    {
        var departamento = (await t.Principal.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var codigo = $"CC{Guid.NewGuid():N}"[..14];
        var codigoCaja = conCaja ? $"CJ{Guid.NewGuid():N}"[..14] : null;
        List<PresentacionFichaDto> presentaciones = [new(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])];
        if (codigoCaja is not null)
            presentaciones.Add(new PresentacionFichaDto(null, "Caja 12", 12_000, false, [new CodigoFichaDto(codigoCaja)]));
        var ficha = await Leer<FichaProductoDto>(await t.Principal.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(t.Encargado.UsuarioId,
            t.SucursalId, new FichaProductoDto(null, nombre, departamento, null, tipo, Impuesto.Iva16, null, true, false,
            [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, presentaciones, [new PrecioFichaDto(null, 1000, 2000)])]))));
        var variante = ficha.Variantes[0];
        if (existencia > 0)
            await MoverAsync(t, variante.Id!.Value, TipoMovimiento.InventarioInicial, existencia, DateTime.UtcNow.AddHours(-1));
        await t.Servicio.CatalogoAlDiaAsync();
        return new Producto(variante.Id!.Value, variante.Presentaciones.Single(p => p.EsBase).Id!.Value,
            variante.Presentaciones.SingleOrDefault(p => !p.EsBase)?.Id, codigo, codigoCaja, nombre);
    }

    /// <summary>Un movimiento del kardex a cierta hora (lo vendido antes de contar, un ajuste después).</summary>
    private static async Task MoverAsync(Tienda t, Guid varianteId, TipoMovimiento tipo, int piezas, DateTime fechaUtc, string? documento = null)
    {
        await using var db = t.Servicio.Base();
        var variante = await db.Variantes.SingleAsync(v => v.Id == varianteId);
        var inventario = new RegistroInventario(db);
        await inventario.RegistrarAsync(piezas > 0
            ? Kardex.Entrada(t.SucursalId, variante, tipo, Cantidad.Piezas(piezas), piezas * 1000L, fechaUtc, documentoTipo: documento ?? OrigenDelMovimiento.Ficticios)
            : Kardex.Salida(t.SucursalId, variante, tipo, Cantidad.Piezas(-piezas), await inventario.ExistenciaAsync(t.SucursalId, varianteId), 1000, fechaUtc,
                motivo: tipo == TipoMovimiento.Ajuste ? "Prueba" : null, documentoTipo: documento ?? OrigenDelMovimiento.Ficticios, documentoId: Guid.NewGuid()));
    }

    /// <summary>El producto, como los que llegan con la lectura: con su ID de eleventa.</summary>
    private static async Task<Producto> DeEleventaAsync(Tienda t, Producto p)
    {
        await using var db = t.Servicio.Base();
        db.MapeosImportacion.Add(new MapeoImportacion
        {
            Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = Random.Shared.Next(100_000, 999_999).ToString(), IdNuevo = p.VarianteId,
        });
        await db.SaveChangesAsync();
        return p;
    }

    /// <summary>Lo que eleventa vendió (−) o recibió (+), como lo anota su lectura en el kardex: un ajuste de tipo conteo a su nombre.</summary>
    private static Task EleventaMovioAsync(Tienda t, Producto p, int piezas, DateTime? fechaUtc = null) =>
        MoverAsync(t, p.VarianteId, TipoMovimiento.Conteo, piezas, fechaUtc ?? DateTime.UtcNow, OrigenDelMovimiento.LecturaEleventa);

    private static async Task<List<ConteoPorCapturarDto>> PorCapturarAsync(Tienda t) =>
        await Leer<List<ConteoPorCapturarDto>>(await t.Caja2.GetAsync(t.DeLaCaja2("conteos-por-capturar")));

    private static Task<HttpResponseMessage> CapturadoAsync(Tienda t, Guid conteo, Guid usuario) =>
        t.Caja2.PostAsJsonAsync(t.DeLaCaja2($"conteos-por-capturar/{conteo}/capturado"), new SolicitudConteoCapturado(usuario));

    /// <summary>Vende en la Caja 2 ahora (después de contar).</summary>
    private static async Task VenderAsync(Tienda t, Producto p, int piezas) =>
        await Leer<TicketDto>(await t.Caja2.PostAsJsonAsync("api/ventas", new SolicitudCobro(t.Caja2Dto.Id, t.Turno2.Id, t.Encargado.UsuarioId,
            [new LineaSolicitada(p.VarianteId, p.Pieza, piezas * 1000L)], [new CobroSolicitado(FormaPago.Efectivo, 100_000)])));

    private static async Task<decimal> HayAsync(Tienda t, Guid varianteId)
    {
        await using var db = t.Servicio.Base();
        return (await db.Existencias.AsNoTracking().SingleOrDefaultAsync(e => e.SucursalId == t.SucursalId && e.VarianteId == varianteId))?.Cantidad.EnUnidades ?? 0;
    }

    private static Task<HttpResponseMessage> MandarAsync(Tienda t, SolicitudMandarConteo s, HttpClient? quien = null) =>
        (quien ?? t.Celular).PostAsJsonAsync(t.Ruta("mandar-conteo"), s);

    private static SolicitudMandarConteo Lista(Tienda t, DateTime? contado, params RenglonMandado[] renglones) =>
        new(Guid.NewGuid(), t.Caja2Dto.Id, contado, null, renglones);

    private static RenglonMandado Piezas(Producto p, int piezas) => new(p.VarianteId, p.Pieza, null, piezas * 1000L);

    private static Task<HttpResponseMessage> AceptarAsync(Tienda t, Guid conteo, Guid usuario, params RenglonAceptado[] renglones) =>
        t.Caja2.PostAsJsonAsync(t.DeLaCaja2($"conteos-recibidos/{conteo}/aceptar"), new SolicitudAceptarConteo(usuario, renglones));

    private static RenglonAceptado Queda(Producto p, int piezas) => new(p.VarianteId, piezas * 1000L);

    private static async Task<List<Bitacora>> BitacoraAsync(Tienda t)
    {
        await using var db = t.Servicio.Base();
        return await db.Bitacora.AsNoTracking().OrderBy(b => b.FechaUtc).ToListAsync();
    }

    [Fact]
    public async Task Dice_que_cajas_reciben_y_por_que_las_demas_no()
    {
        await using var t = await TiendaAsync();
        // La caja principal con un turno del cajero (que no puede aceptar conteos); la Caja 2, con el del encargado.
        await Leer<TurnoDto>(await t.Principal.PostAsJsonAsync("api/turnos", new SolicitudTurno(t.Caja1.Id, t.Cajero.UsuarioId, 0)));

        var cajas = await Leer<List<CajaParaContarDto>>(await t.Celular.GetAsync(t.Ruta("para-contar")));
        Assert.DoesNotContain(cajas, c => c.Id == t.CelularId);
        var caja2 = Assert.Single(cajas, c => c.Id == t.Caja2Dto.Id);
        Assert.Equal((true, "Encargado de prueba", null, null, 0), (caja2.Recibe, caja2.Atiende, caja2.Codigo, caja2.PorQue, caja2.Pendientes));
        var caja1 = Assert.Single(cajas, c => c.Id == t.Caja1.Id);
        Assert.False(caja1.Recibe);
        Assert.Equal("sin-permiso", caja1.Codigo);
        Assert.Equal($"Cajero de prueba tiene el turno de la {t.Caja1.Nombre} y no puede aceptar conteos (le falta «Conteo completo de un departamento»): "
            + "que abra turno ahí quien puede, o mándala a otra caja.", caja1.PorQue);

        var p = await ProductoAsync(t, "Corrector para ver las cajas", 5);
        var sinPermiso = await Error(await MandarAsync(t, Lista(t, null, Piezas(p, 5)) with { Destino = t.Caja1.Id }), HttpStatusCode.Conflict);
        Assert.Equal(("sin-permiso", caja1.PorQue), (sinPermiso.Codigo, sinPermiso.Mensaje));

        // Sin turno abierto (se cerró), no recibe.
        await using (var db = t.Servicio.Base())
        {
            var turno = await db.Turnos.SingleAsync(x => x.Id == t.Turno2.Id);
            turno.CerradoUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        caja2 = (await Leer<List<CajaParaContarDto>>(await t.Celular.GetAsync(t.Ruta("para-contar")))).Single(c => c.Id == t.Caja2Dto.Id);
        Assert.Equal((false, "sin-turno", "La Caja 2 no tiene un turno abierto: que abran turno ahí y vuelve a mandarla."), (caja2.Recibe, caja2.Codigo, caja2.PorQue));
        var sinTurno = await Error(await MandarAsync(t, Lista(t, null, Piezas(p, 5))), HttpStatusCode.Conflict);
        Assert.Equal(("sin-turno", caja2.PorQue), (sinTurno.Codigo, sinTurno.Mensaje));
    }

    [Fact]
    public async Task La_caja_de_12_se_convierte_los_renglones_se_suman_y_mandarla_otra_vez_no_la_duplica()
    {
        await using var t = await TiendaAsync();
        var lapiz = await ProductoAsync(t, "Lápiz para contar por caja", 30, conCaja: true);
        var goma = await ProductoAsync(t, "Goma para contar", 4);
        var contado = DateTime.UtcNow.AddMinutes(-5);
        // Dos cajas por su variante y presentación, cinco sueltas por su código (con el 0 del EAN-13), la goma por su código.
        var s = new SolicitudMandarConteo(Guid.NewGuid(), t.Caja2Dto.Id, contado, t.Cajero.UsuarioId,
            [new RenglonMandado(lapiz.VarianteId, lapiz.Caja, null, 2000), new RenglonMandado(null, null, lapiz.Codigo, 5000), new RenglonMandado(null, null, goma.Codigo, 3000)]);

        var mandada = await Leer<EstadoConteoDto>(await MandarAsync(t, s));
        Assert.Equal((s.Id, t.Caja2Dto.Id, "Caja 2", "recibida", 2, 0), (mandada.Id, mandada.Destino, mandada.Caja, mandada.Estado, mandada.Productos, mandada.Aplicados));
        Assert.Equal([("Lápiz para contar por caja", 29m), ("Goma para contar", 3m)], mandada.Renglones.Select(r => (r.Descripcion, r.Contado)));
        Assert.All(mandada.Renglones, r => Assert.False(r.Aplicado));
        Assert.Equal(contado, mandada.ContadoUtc, TimeSpan.FromSeconds(1));

        // Otra vez (se perdió la respuesta): lo mismo, sin otra lista. Otro celular con el mismo Id: no.
        Assert.Equal(mandada.Renglones, (await Leer<EstadoConteoDto>(await MandarAsync(t, s))).Renglones);
        await using (var db = t.Servicio.Base())
            Assert.Equal(1, await db.ConteosDelCelular.CountAsync(c => c.Id == s.Id));
        var otro = t.Servicio.Fabrica.CreateClient();
        var alta = await Leer<AltaCajaDto>(await otro.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", t.SucursalId, null, "Celular de Ana", "CA", "Moto G")));
        otro.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, alta.Llave);
        var deOtro = await Error(await otro.PostAsJsonAsync($"api/cajas/{alta.Caja.Id}/mandar-conteo", s), HttpStatusCode.Conflict);
        Assert.Equal(("otro-celular", "Esa lista es de otro celular."), (deOtro.Codigo, deOtro.Mensaje));
        Assert.Equal(HttpStatusCode.NotFound, (await otro.GetAsync($"api/cajas/{alta.Caja.Id}/conteos/{s.Id}")).StatusCode);

        // El celular pregunta cómo va; la caja la ve, con quién contó y cómo llegó cada producto. Nada cambió todavía.
        Assert.Equal("recibida", (await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{s.Id}")))).Estado);
        Assert.Equal(s.Id, Assert.Single(await Leer<List<EstadoConteoDto>>(await t.Celular.GetAsync(t.Ruta("conteos")))).Id);
        var recibida = Assert.Single(await Leer<List<ConteoRecibidoDto>>(await t.Caja2.GetAsync(t.DeLaCaja2("conteos-recibidos"))));
        Assert.Equal(("Celular de Luis", "Cajero de prueba", 2), (recibida.De, recibida.Conto, recibida.Productos));
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        Assert.Equal([("2 Caja 12 + 5 Pieza", 29m, 0m, 30m), ((string?)null, 3m, 0m, 4m)], revisar.Renglones.Select(r => (r.Detalle, r.Contado, r.Desde, r.Hoy)));
        Assert.Equal(lapiz.Codigo, revisar.Renglones[0].Codigo);
        Assert.Equal((30m, 4m), (await HayAsync(t, lapiz.VarianteId), await HayAsync(t, goma.VarianteId)));
        Assert.Equal(1, (await Leer<List<CajaParaContarDto>>(await t.Celular.GetAsync(t.Ruta("para-contar")))).Single(c => c.Id == t.Caja2Dto.Id).Pendientes);
        Assert.Contains(await BitacoraAsync(t), b => b.Accion == AccionControlada.ContarInventario && b.UsuarioId == t.Cajero.UsuarioId
            && b.Detalle.StartsWith("Mandó un conteo de Celular de Luis a la Caja 2: 2 productos (contó Cajero de prueba), contado a las ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Lo_que_no_se_puede_mandar_lo_dice_en_espanol_con_su_codigo()
    {
        await using var t = await TiendaAsync();
        var p = await ProductoAsync(t, "Corrector de los errores", 5);
        var copia = await ProductoAsync(t, "Engargolado de prueba", 0, tipo: TipoProducto.Servicio);
        async Task<(string?, string)> Mandar(SolicitudMandarConteo s, HttpStatusCode estado = HttpStatusCode.BadRequest, HttpClient? quien = null)
        {
            var e = await Error(await MandarAsync(t, s, quien), estado);
            return (e.Codigo, e.Mensaje);
        }

        Assert.Equal(("vacio", "La lista está vacía."), await Mandar(Lista(t, null)));
        Assert.Equal(("sin-id", "La lista no trae su número: actualiza la app."), await Mandar(Lista(t, null, Piezas(p, 1)) with { Id = Guid.Empty }));
        Assert.Equal(("cantidad", "Una cantidad de la lista no es válida: va de 0 a 99,999."), await Mandar(Lista(t, null, Piezas(p, -1))));
        Assert.Equal(("cantidad", "«Corrector de los errores» se cuenta en piezas enteras."),
            await Mandar(Lista(t, null, new RenglonMandado(p.VarianteId, null, null, 1500))));
        Assert.Equal(("no-esta", "«7501234567890» ya no está en el catálogo de la caja principal: quítalo de la lista."),
            await Mandar(Lista(t, null, Piezas(p, 1), new RenglonMandado(null, null, "7501234567890", 1000))));
        Assert.Equal(("sin-inventario", "«Engargolado de prueba» no lleva inventario (es un servicio): quítalo de la lista."),
            await Mandar(Lista(t, null, Piezas(copia, 1))));
        Assert.Equal(("otra-caja-destino", "Esa caja ya no está en la tienda: elige otra."), await Mandar(Lista(t, null, Piezas(p, 1)) with { Destino = t.CelularId }));
        Assert.Equal(("contado-viejo", "Esta lista se contó hace más de 7 días: desde entonces se vendió mucho; cuenta otra vez."),
            await Mandar(Lista(t, DateTime.UtcNow.AddDays(-8), Piezas(p, 1))));
        Assert.Equal(("demasiados", "La lista trae 501 renglones; van hasta 500: pártela en dos."),
            await Mandar(Lista(t, null, [.. Enumerable.Repeat(Piezas(p, 1), 501)])));
        Assert.Equal(("sin-llave", "Solo un celular dado de alta manda conteos a las cajas."),
            await Mandar(Lista(t, null, Piezas(p, 1)), HttpStatusCode.Unauthorized, t.Servicio.Fabrica.CreateClient()));
        // Con la llave de otra caja: no es la suya.
        Assert.Equal("otra-caja", (await Error(await t.Caja2.PostAsJsonAsync(t.Ruta("mandar-conteo"), Lista(t, null, Piezas(p, 1))), HttpStatusCode.Forbidden)).Codigo);
        Assert.Equal(("no-esta", "Esa lista no llegó a ninguna caja: mándala otra vez."),
            (await Error(await t.Celular.GetAsync(t.Ruta($"conteos/{Guid.NewGuid()}")), HttpStatusCode.NotFound) is var e ? (e.Codigo, e.Mensaje) : default));
        // Contado «en el futuro» (el reloj del celular adelantado): cuenta desde que llegó.
        var adelantada = await Leer<EstadoConteoDto>(await MandarAsync(t, Lista(t, DateTime.UtcNow.AddHours(3), Piezas(p, 5))));
        Assert.Equal(adelantada.RecibidoUtc, adelantada.ContadoUtc);
        await using var db = t.Servicio.Base();
        Assert.Equal(1, await db.ConteosDelCelular.CountAsync());
    }

    [Fact]
    public async Task Al_aceptarla_lo_vendido_despues_de_contar_sigue_contando_y_lo_que_no_viene_no_se_toca()
    {
        await using var t = await TiendaAsync();
        var p = await ProductoAsync(t, "Cuaderno para aceptar", 20);
        var otro = await ProductoAsync(t, "Cuaderno que no se contó", 9);
        // Se vendieron 2 antes de contar (el anaquel ya no los tiene), se contaron 15 (faltaban 3) y después se vendieron 3 más.
        await MoverAsync(t, p.VarianteId, TipoMovimiento.Venta, -2, DateTime.UtcNow.AddMinutes(-30));
        var s = Lista(t, DateTime.UtcNow.AddMinutes(-3), Piezas(p, 15));
        await Leer<EstadoConteoDto>(await MandarAsync(t, s));
        await VenderAsync(t, p, 3);

        // La caja ve lo que se vendió desde que se contó: quedarán 12; hoy dice 15.
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        Assert.Equal((15m, -3m, 15m, null), (revisar.Renglones[0].Contado, revisar.Renglones[0].Desde, revisar.Renglones[0].Hoy, revisar.Renglones[0].Superado));

        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(p, 15)));
        Assert.Equal(("aceptada", "Encargado de prueba", 1), (aceptada.Estado, aceptada.Resolvio, aceptada.Aplicados));
        Assert.Equal((15m, (decimal?)15m, true, (string?)null), (aceptada.Renglones[0].Contado, aceptada.Renglones[0].Aceptado, aceptada.Renglones[0].Aplicado,
            aceptada.Renglones[0].Nota));
        Assert.Equal((12m, 9m), (await HayAsync(t, p.VarianteId), await HayAsync(t, otro.VarianteId)));
        Assert.Equal("aceptada", (await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{s.Id}")))).Estado);
        Assert.Empty(await Leer<List<ConteoRecibidoDto>>(await t.Caja2.GetAsync(t.DeLaCaja2("conteos-recibidos"))));

        // En el kardex: la diferencia como conteo, de esta lista; en la bitácora: quién, con qué celular y lo que cambió.
        await using (var db = t.Servicio.Base())
        {
            var movimiento = await db.MovimientosInventario.AsNoTracking().SingleAsync(m => m.DocumentoId == s.Id);
            Assert.Equal((TipoMovimiento.Conteo, nameof(ConteoDelCelular), p.VarianteId, -3m), (movimiento.Tipo, movimiento.DocumentoTipo, movimiento.VarianteId,
                movimiento.Cantidad.EnUnidades));
            Assert.Empty(await new RegistroInventario(db).VerificarExistenciasAsync());
        }
        var aplico = Assert.Single(await BitacoraAsync(t), b => b.Accion == AccionControlada.ConteoCompleto);
        Assert.Equal((t.Encargado.UsuarioId, t.Caja2Dto.Id, -3000L), (aplico.UsuarioId!.Value, aplico.CajaId!.Value, aplico.MontoCentavos!.Value));
        Assert.Matches(@"^Aplicó el conteo de Celular de Luis, contado a las \d\d:\d\d: 1 producto, 1 con diferencia$", aplico.Detalle);
        // Inventario › Movimientos dice de dónde salió y quién lo aceptó.
        var movimientos = await Leer<MovimientosInventarioDto>(await t.Principal.GetAsync(
            $"api/sucursales/{t.SucursalId}/inventario/movimientos?usuarioId={t.Encargado.UsuarioId}&q={Uri.EscapeDataString(p.Nombre)}"));
        var renglon = Assert.Single(movimientos.Movimientos, r => r.Clase == ClaseMovimiento.Conteo);
        Assert.Equal(("del celular · Celular de Luis", "Encargado de prueba"), (renglon.Documento, renglon.Quien));

        // Otra vez: ya se aplicó.
        var otraVez = await Error(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(p, 15)), HttpStatusCode.Conflict);
        Assert.Equal(("ya-resuelta", "Esa lista ya se aplicó."), (otraVez.Codigo, otraVez.Mensaje));
    }

    [Fact]
    public async Task Con_cambios_en_la_caja_y_rechazada_y_sin_permiso()
    {
        await using var t = await TiendaAsync();
        var a = await ProductoAsync(t, "Regla de 30 cm", 10);
        var b = await ProductoAsync(t, "Regla de 15 cm", 10);
        var c = await ProductoAsync(t, "Regla de 20 cm", 10);
        var s = Lista(t, DateTime.UtcNow.AddMinutes(-1), Piezas(a, 8), Piezas(b, 7), Piezas(c, 10));
        await Leer<EstadoConteoDto>(await MandarAsync(t, s));

        // El cajero no puede: queda el intento; nada cambia.
        var sinPermiso = await Error(await AceptarAsync(t, s.Id, t.Cajero.UsuarioId, Queda(a, 8)), HttpStatusCode.Forbidden);
        Assert.Equal("no-permitido", sinPermiso.Codigo);
        Assert.Contains(await BitacoraAsync(t), x => x.UsuarioId == t.Cajero.UsuarioId && x.Accion == AccionControlada.ConteoCompleto
            && x.Resultado == ResultadoBitacora.Negado);
        // Desde otra caja, con su llave: no.
        Assert.Equal("otra-caja", (await Error(await t.Celular.PostAsJsonAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}/aceptar"),
            new SolicitudAceptarConteo(t.Encargado.UsuarioId, [Queda(a, 8)])), HttpStatusCode.Forbidden)).Codigo);
        Assert.Equal(("vacio", "No queda ningún producto: si no se aplica nada, recházala."),
            (await Error(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId), HttpStatusCode.BadRequest) is var e ? (e.Codigo, e.Mensaje) : default));

        // La regla de 30 se corrige a 9, la de 15 se quita, la de 20 tal cual.
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(a, 9), Queda(c, 10)));
        Assert.Equal(("aceptada-con-cambios", 2), (aceptada.Estado, aceptada.Aplicados));
        Assert.Equal([("En la caja lo cambiaron a 9.", true), ("Lo quitaron en la caja: no cambió.", false), ((string?)null, true)],
            aceptada.Renglones.Select(r => (r.Nota, r.Aplicado)));
        Assert.Equal((9m, 10m, 10m), (await HayAsync(t, a.VarianteId), await HayAsync(t, b.VarianteId), await HayAsync(t, c.VarianteId)));
        Assert.Contains(await BitacoraAsync(t), x => x.Accion == AccionControlada.ConteoCompleto && x.Resultado == ResultadoBitacora.Hecho
            && x.Detalle.EndsWith(": 2 productos, 1 con diferencia; cambió 1 producto; quitó 1 producto", StringComparison.Ordinal));

        // Otra lista, rechazada con su motivo: nada cambia.
        var r = Lista(t, null, Piezas(a, 1));
        await Leer<EstadoConteoDto>(await MandarAsync(t, r));
        var rechazada = await Leer<EstadoConteoDto>(await t.Caja2.PostAsJsonAsync(t.DeLaCaja2($"conteos-recibidos/{r.Id}/rechazar"),
            new SolicitudRechazarConteo(t.Encargado.UsuarioId, "  Contó solo el anaquel  ")));
        Assert.Equal(("rechazada", "Contó solo el anaquel", 0, "Encargado de prueba"), (rechazada.Estado, rechazada.Motivo, rechazada.Aplicados, rechazada.Resolvio));
        Assert.Equal(9m, await HayAsync(t, a.VarianteId));
        Assert.Contains(await BitacoraAsync(t), x => x.Detalle.StartsWith("Rechazó el conteo de Celular de Luis, contado a las ", StringComparison.Ordinal)
            && x.Detalle.EndsWith(": 1 producto, nada cambió. Motivo: Contó solo el anaquel", StringComparison.Ordinal));
        Assert.Equal("Esa lista ya se rechazó.", (await Error(await AceptarAsync(t, r.Id, t.Encargado.UsuarioId, Queda(a, 1)), HttpStatusCode.Conflict)).Mensaje);
        Assert.Equal("rechazada", (await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{r.Id}")))).Estado);
    }

    [Fact]
    public async Task Con_dos_listas_del_mismo_producto_vale_la_que_se_conto_al_final_en_cualquier_orden()
    {
        await using var t = await TiendaAsync();
        var p = await ProductoAsync(t, "Pegamento en barra", 20);
        var q = await ProductoAsync(t, "Pegamento líquido", 20);
        var ajustado = await ProductoAsync(t, "Pegamento blanco", 20);
        // La vieja: 10 de cada uno hace 5 minutos. Se vende 1. La nueva: 7 hace 3 minutos. Se vende 1 más.
        var vieja = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(p, 10), Piezas(q, 10), Piezas(ajustado, 10));
        await Leer<EstadoConteoDto>(await MandarAsync(t, vieja));
        await MoverAsync(t, p.VarianteId, TipoMovimiento.Venta, -1, DateTime.UtcNow.AddMinutes(-4));
        await MoverAsync(t, q.VarianteId, TipoMovimiento.Venta, -1, DateTime.UtcNow.AddMinutes(-4));
        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-3), Piezas(p, 7), Piezas(q, 7));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        await VenderAsync(t, p, 1);
        await VenderAsync(t, q, 1);
        // Del blanco, un ajuste después de la vieja: vale el ajuste.
        await MoverAsync(t, ajustado.VarianteId, TipoMovimiento.Ajuste, -5, DateTime.UtcNow.AddMinutes(-2), nameof(AjusteInventario));

        // De la barra, primero la nueva y luego la vieja: la vieja ya no cambia nada de ella.
        await Leer<EstadoConteoDto>(await AceptarAsync(t, nueva.Id, t.Encargado.UsuarioId, Queda(p, 7)));
        Assert.Equal(6m, await HayAsync(t, p.VarianteId));
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{vieja.Id}")));
        Assert.Matches(@"^Ya se contó después con Celular de Luis, a las \d\d:\d\d: vale ese\.$", revisar.Renglones[0].Superado);
        Assert.Null(revisar.Renglones[1].Superado);
        Assert.Matches(@"^Ya se contó o se ajustó después, a las \d\d:\d\d: vale eso\.$", revisar.Renglones[2].Superado);
        var vieja1 = await Leer<EstadoConteoDto>(await AceptarAsync(t, vieja.Id, t.Encargado.UsuarioId, Queda(p, 10), Queda(q, 10), Queda(ajustado, 10)));
        Assert.Equal("aceptada", vieja1.Estado);
        Assert.Equal([false, true, false], vieja1.Renglones.Select(r => r.Aplicado));
        Assert.Equal("No se aplicó: ya se había contado después.", vieja1.Renglones[0].Nota);
        Assert.Equal(6m, await HayAsync(t, p.VarianteId));
        Assert.Equal(15m, await HayAsync(t, ajustado.VarianteId));
        // Del líquido (en la nueva lo quitaron), la vieja quedó aplicada: 10, menos los 2 vendidos después, 8. Otra lista contada
        // después (hace 3 minutos, 7) y aceptada al final manda: lo de la vieja no cuenta como movimiento, solo lo vendido, 7 − 1 = 6.
        Assert.Equal(8m, await HayAsync(t, q.VarianteId));
        var delLiquido = await Leer<EstadoConteoDto>(await MandarAsync(t, Lista(t, DateTime.UtcNow.AddMinutes(-3), Piezas(q, 7))));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, delLiquido.Id, t.Encargado.UsuarioId, Queda(q, 7)));
        Assert.Equal(6m, await HayAsync(t, q.VarianteId));
        await using var db = t.Servicio.Base();
        Assert.Empty(await new RegistroInventario(db).VerificarExistenciasAsync());
    }

    [Fact]
    public async Task Los_ajustes_de_la_lectura_de_eleventa_son_movimiento_y_no_otro_conteo()
    {
        // Fuera del piloto (una tienda que ya dejó eleventa trae esos movimientos en su kardex): lo que anotó la lectura después de
        // contar cuenta como movido; un conteo de verdad hecho después sigue ganando.
        await using var t = await TiendaAsync();
        var leido = await ProductoAsync(t, "Sacapuntas que movió eleventa", 20);
        var contado = await ProductoAsync(t, "Sacapuntas contado después", 20);
        var s = Lista(t, DateTime.UtcNow.AddMinutes(-10), Piezas(leido, 15), Piezas(contado, 15));
        await Leer<EstadoConteoDto>(await MandarAsync(t, s));
        await EleventaMovioAsync(t, leido, -3, DateTime.UtcNow.AddMinutes(-5));
        await MoverAsync(t, contado.VarianteId, TipoMovimiento.Conteo, -3, DateTime.UtcNow.AddMinutes(-5));

        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        Assert.Equal((-3m, 17m, null), (revisar.Renglones[0].Desde, revisar.Renglones[0].Hoy, revisar.Renglones[0].Superado));
        Assert.Matches(@"^Ya se contó o se ajustó después, a las \d\d:\d\d: vale eso\.$", revisar.Renglones[1].Superado);
        Assert.Null(revisar.Eleventa);
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(leido, 15), Queda(contado, 15)));
        Assert.Equal([true, false], aceptada.Renglones.Select(r => r.Aplicado));
        Assert.All(aceptada.Renglones, r => Assert.Null(r.Eleventa));
        // Contó 15 y eleventa vendió 3 después: quedan 12 (antes no se aplicaba). El otro se queda como lo dejó su conteo.
        Assert.Equal((12m, 17m), (await HayAsync(t, leido.VarianteId), await HayAsync(t, contado.VarianteId)));
        Assert.Empty(await PorCapturarAsync(t));
    }

    [Fact]
    public async Task La_hora_del_celular_se_corrige_y_cada_producto_cuenta_desde_su_ultimo_escaneo()
    {
        await using var t = await TiendaAsync();
        var primero = await ProductoAsync(t, "Tijeras contadas al principio", 10);
        var ultimo = await ProductoAsync(t, "Tijeras contadas al final", 10);
        // El reloj del celular va una hora atrasado. Contó las primeras hace 30 minutos y terminó hace 10; a los 20 se vendió una de cada una.
        var reloj = TimeSpan.FromHours(-1);
        var ahora = DateTime.UtcNow;
        var s = new SolicitudMandarConteo(Guid.NewGuid(), t.Caja2Dto.Id, ahora.AddMinutes(-10) + reloj, null,
            [Piezas(primero, 9) with { ContadoUtc = ahora.AddMinutes(-30) + reloj }, Piezas(ultimo, 9)], EnviadoUtc: ahora + reloj);
        await MoverAsync(t, primero.VarianteId, TipoMovimiento.Venta, -1, ahora.AddMinutes(-20));
        await MoverAsync(t, ultimo.VarianteId, TipoMovimiento.Venta, -1, ahora.AddMinutes(-20));

        var mandada = await Leer<EstadoConteoDto>(await MandarAsync(t, s));
        Assert.Equal(ahora.AddMinutes(-10), mandada.ContadoUtc, TimeSpan.FromSeconds(5));
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        // Las primeras: la venta fue después de contarlas (9 − 1 = 8). Las últimas: fue antes, ya venía en lo contado.
        Assert.Equal([-1m, 0m], revisar.Renglones.Select(r => r.Desde));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(primero, 9), Queda(ultimo, 9)));
        Assert.Equal((8m, 9m), (await HayAsync(t, primero.VarianteId), await HayAsync(t, ultimo.VarianteId)));
    }

    [Fact]
    public async Task En_el_piloto_las_cajas_reciben_y_aceptar_no_mueve_existencias_deja_la_lista_por_capturar()
    {
        var lectura = new LecturaDePrueba();
        await using var t = await PilotoAsync(lectura);
        var cuaderno = await DeEleventaAsync(t, await ProductoAsync(t, "Cuaderno del piloto", 20));
        var goma = await DeEleventaAsync(t, await ProductoAsync(t, "Goma del piloto", 9));
        var deAqui = await ProductoAsync(t, "Producto dado de alta aquí", 4);

        // El celular pregunta: la Caja 2 recibe, como fuera del piloto, y la lista llega.
        var caja2 = Assert.Single(await Leer<List<CajaParaContarDto>>(await t.Celular.GetAsync(t.Ruta("para-contar"))), c => c.Id == t.Caja2Dto.Id);
        Assert.Equal((true, (string?)null, (string?)null), (caja2.Recibe, caja2.Codigo, caja2.PorQue));
        var s = Lista(t, DateTime.UtcNow.AddMinutes(-3), Piezas(cuaderno, 15), Piezas(goma, 9), Piezas(deAqui, 3));
        Assert.Equal("recibida", (await Leer<EstadoConteoDto>(await MandarAsync(t, s))).Estado);
        // Después de contar: esta caja vendió 1 cuaderno, y eleventa vendió 3 que la lectura de cada 5 minutos todavía no trae.
        await VenderAsync(t, cuaderno, 1);
        lectura.AlLeer = () => EleventaMovioAsync(t, cuaderno, -3);

        // Al abrirla se lee eleventa: lo que vendió cuenta como movido (no como «ya se contó después») y se compara contra lo de allá.
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        Assert.Equal(1, lectura.Lecturas);
        Assert.Equal((PapeleriaPos.Servicio.ApiConteosDelCelular.SeCapturaEnEleventa, (string?)null), (revisar.Eleventa, revisar.SinLectura));
        Assert.Equal([(15m, -4m, 16m, null), (9m, 0m, 9m, null), (3m, 0m, 4m, "No está en eleventa: dalo de alta allá.")],
            revisar.Renglones.Select(r => (r.Contado, r.Desde, r.Hoy, r.Superado)));

        // Entre abrirla y aceptarla eleventa vende 1 más: aceptar vuelve a leer.
        lectura.AlLeer = () => EleventaMovioAsync(t, cuaderno, -1);
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(cuaderno, 15), Queda(goma, 9), Queda(deAqui, 3)));
        Assert.Equal(2, lectura.Lecturas);
        Assert.Equal(("aceptada", "Encargado de prueba", 1), (aceptada.Estado, aceptada.Resolvio, aceptada.Aplicados));
        // Contó 15, desde entonces salieron 5 (1 aquí y 4 en eleventa): deben quedar 10, y eleventa dice 15. La diferencia es −5.
        Assert.Equal([(false, "por-capturar", "Por capturar en eleventa: -5."), (true, null, null), (false, null, "No está en eleventa: dalo de alta allá.")],
            aceptada.Renglones.Select(r => (r.Aplicado, r.Eleventa, r.Nota)));
        // Aquí no cambió ninguna existencia ni entró nada al kardex por la lista.
        Assert.Equal((15m, 9m, 4m), (await HayAsync(t, cuaderno.VarianteId), await HayAsync(t, goma.VarianteId), await HayAsync(t, deAqui.VarianteId)));
        await using (var db = t.Servicio.Base())
        {
            Assert.False(await db.MovimientosInventario.AnyAsync(m => m.DocumentoId == s.Id));
            Assert.Empty(await new RegistroInventario(db).VerificarExistenciasAsync());
            Assert.False(await db.EnviosAEleventa.AnyAsync());
        }
        var acepto = Assert.Single(await BitacoraAsync(t), b => b.Accion == AccionControlada.ConteoCompleto);
        Assert.Null(acepto.MontoCentavos);
        Assert.Matches(@"^Aceptó el conteo de Celular de Luis, contado a las \d\d:\d\d: 2 productos, 1 con diferencia por capturar en eleventa "
            + @"\(aquí no cambió ninguna existencia\); 1 producto no está en eleventa$", acepto.Detalle);
        Assert.Empty(await Leer<List<ConteoRecibidoDto>>(await t.Caja2.GetAsync(t.DeLaCaja2("conteos-recibidos"))));

        // La lista por capturar: solo lo que tiene diferencia, con lo que había, la diferencia y cómo debe quedar.
        var porCapturar = Assert.Single(await PorCapturarAsync(t));
        Assert.Equal((s.Id, "Celular de Luis", "Encargado de prueba", 1), (porCapturar.Id, porCapturar.De, porCapturar.Acepto, porCapturar.Cuadran));
        var renglon = Assert.Single(porCapturar.Renglones);
        Assert.Equal(("Cuaderno del piloto", cuaderno.Codigo, 15m, -5m, 15m, -5m, 10m),
            (renglon.Descripcion, renglon.Codigo, renglon.Contado, renglon.Desde, renglon.Habia, renglon.Diferencia, renglon.DebeQuedar));
        // El celular ve lo mismo al preguntar.
        Assert.Equal("por-capturar", (await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{s.Id}")))).Renglones[0].Eleventa);

        // En Excel, con su permiso.
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-por-capturar/{s.Id}/excel?usuarioId={t.Cajero.UsuarioId}"))).StatusCode);
        var excel = await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-por-capturar/{s.Id}/excel?usuarioId={t.Encargado.UsuarioId}"));
        Assert.True(excel.IsSuccessStatusCode, await excel.Content.ReadAsStringAsync());
        Assert.Matches(@"^Conteo por capturar en eleventa Celular de Luis \d{4}-\d\d-\d\d \d\d\.\d\d\.xlsx$", excel.Content.Headers.ContentDisposition!.FileNameStar
            ?? excel.Content.Headers.ContentDisposition.FileName!.Trim('"'));
        using (var libro = new XLWorkbook(new MemoryStream(await excel.Content.ReadAsByteArrayAsync())))
        {
            var hoja = libro.Worksheet("Por capturar en eleventa");
            var titulos = hoja.RowsUsed().Single(f => f.Cell(1).GetString() == "Producto");
            Assert.Equal(["Producto", "Código", "Contado", "Desde que se contó", "Había", "Diferencia", "Debe quedar", "Unidad"],
                titulos.CellsUsed().Select(c => c.GetString()));
            var fila = hoja.Row(titulos.RowNumber() + 1);
            Assert.Equal(("Cuaderno del piloto", 15d, -5d, 15d, -5d, 10d), (fila.Cell(1).GetString(), fila.Cell(3).GetDouble(), fila.Cell(4).GetDouble(),
                fila.Cell(5).GetDouble(), fila.Cell(6).GetDouble(), fila.Cell(7).GetDouble()));
        }

        // «Ya lo capturé en eleventa»: con el permiso. Cierra la lista, pide una lectura y sigue sin mover nada aquí.
        Assert.Equal("no-permitido", (await Error(await CapturadoAsync(t, s.Id, t.Cajero.UsuarioId), HttpStatusCode.Forbidden)).Codigo);
        Assert.Single(await PorCapturarAsync(t));
        var cerrada = await Leer<EstadoConteoDto>(await CapturadoAsync(t, s.Id, t.Encargado.UsuarioId));
        Assert.Equal(("aceptada", 2), (cerrada.Estado, cerrada.Aplicados));
        Assert.Equal((true, "capturado", "Capturado en eleventa: -5."), (cerrada.Renglones[0].Aplicado, cerrada.Renglones[0].Eleventa, cerrada.Renglones[0].Nota));
        Assert.Empty(await PorCapturarAsync(t));
        Assert.Equal(1, lectura.Pedidas);
        Assert.Equal(15m, await HayAsync(t, cuaderno.VarianteId));
        Assert.Contains(await BitacoraAsync(t), b => b.Accion == AccionControlada.ConteoCompleto && b.UsuarioId == t.Encargado.UsuarioId
            && b.Detalle.StartsWith("Dijo que ya capturó en eleventa el conteo de Celular de Luis, contado a las ", StringComparison.Ordinal)
            && b.Detalle.EndsWith(": 1 producto con diferencia", StringComparison.Ordinal));
        var otraVez = await Error(await CapturadoAsync(t, s.Id, t.Encargado.UsuarioId), HttpStatusCode.Conflict);
        Assert.Equal(("nada-por-capturar", "Esa lista ya no tiene nada por capturar en eleventa."), (otraVez.Codigo, otraVez.Mensaje));
        // El Excel se puede sacar todavía (por si se cerró antes de guardarlo).
        Assert.True((await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-por-capturar/{s.Id}/excel?usuarioId={t.Encargado.UsuarioId}"))).IsSuccessStatusCode);
    }

    [Fact]
    public async Task En_el_piloto_si_eleventa_no_contesta_no_se_acepta_y_rechazar_sigue_igual()
    {
        var lectura = new LecturaDePrueba { Falla = "La PC de eleventa no contesta." };
        await using var t = await PilotoAsync(lectura);
        var p = await DeEleventaAsync(t, await ProductoAsync(t, "Marcador del piloto", 10));
        var s = Lista(t, null, Piezas(p, 4));
        await Leer<EstadoConteoDto>(await MandarAsync(t, s));

        // Se puede ver (con lo de la última lectura, y lo dice), pero no aceptar.
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{s.Id}")));
        Assert.Equal("Eleventa no contesta: lo que se ve es de su última lectura. Para aceptarla hace falta que conteste.", revisar.SinLectura);
        // El permiso va primero.
        Assert.Equal("no-permitido", (await Error(await AceptarAsync(t, s.Id, t.Cajero.UsuarioId, Queda(p, 4)), HttpStatusCode.Forbidden)).Codigo);
        var sinEleventa = await Error(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(p, 4)), HttpStatusCode.Conflict);
        Assert.Equal(("eleventa-no-contesta", "Eleventa no contesta: sin su existencia de ahora no se puede calcular la diferencia. Inténtalo en un momento."),
            (sinEleventa.Codigo, sinEleventa.Mensaje));
        Assert.Equal("recibida", (await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{s.Id}")))).Estado);
        Assert.Equal(10m, await HayAsync(t, p.VarianteId));

        // Cuando contesta, se acepta. Otra lista, rechazada: como siempre, sin leer eleventa.
        lectura.Falla = null;
        Assert.Equal("aceptada", (await Leer<EstadoConteoDto>(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(p, 4)))).Estado);
        Assert.Equal(-6m, Assert.Single(Assert.Single(await PorCapturarAsync(t)).Renglones).Diferencia);
        var otra = Lista(t, null, Piezas(p, 1));
        await Leer<EstadoConteoDto>(await MandarAsync(t, otra));
        var lecturas = lectura.Lecturas;
        Assert.Equal("rechazada", (await Leer<EstadoConteoDto>(await t.Caja2.PostAsJsonAsync(t.DeLaCaja2($"conteos-recibidos/{otra.Id}/rechazar"),
            new SolicitudRechazarConteo(t.Encargado.UsuarioId, null)))).Estado);
        Assert.Equal(lecturas, lectura.Lecturas);
        // Ya aceptada: no se vuelve a leer eleventa para decirlo.
        Assert.Equal("ya-resuelta", (await Error(await AceptarAsync(t, s.Id, t.Encargado.UsuarioId, Queda(p, 4)), HttpStatusCode.Conflict)).Codigo);
        Assert.Equal(lecturas, lectura.Lecturas);
    }

    [Fact]
    public async Task En_el_piloto_con_dos_listas_del_mismo_producto_solo_se_captura_la_que_se_conto_al_final()
    {
        var lectura = new LecturaDePrueba();
        await using var t = await PilotoAsync(lectura);
        var p = await DeEleventaAsync(t, await ProductoAsync(t, "Pegamento del piloto", 20));
        var q = await DeEleventaAsync(t, await ProductoAsync(t, "Silicón del piloto", 20));
        // La vieja (hace 5 minutos): 17 y 17. Aceptada: −3 y −3 por capturar.
        var vieja = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(p, 17), Piezas(q, 17));
        await Leer<EstadoConteoDto>(await MandarAsync(t, vieja));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, vieja.Id, t.Encargado.UsuarioId, Queda(p, 17), Queda(q, 17)));
        Assert.Equal([-3m, -3m], Assert.Single(await PorCapturarAsync(t)).Renglones.Select(r => r.Diferencia));

        // La nueva (hace 3 minutos) trae el pegamento otra vez, 16: la caja avisa que reemplaza a la otra, y al aceptarla aquella ya no se captura.
        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-3), Piezas(p, 16));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        var revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{nueva.Id}")));
        Assert.Null(revisar.Renglones[0].Superado);
        Assert.Matches(@"^Tiene una diferencia por capturar de otra lista \(Celular de Luis, contada a las \d\d:\d\d\): al aceptar esta, aquella ya no se captura\.$",
            revisar.Renglones[0].Aviso);
        await Leer<EstadoConteoDto>(await AceptarAsync(t, nueva.Id, t.Encargado.UsuarioId, Queda(p, 16)));
        var listas = await PorCapturarAsync(t);
        Assert.Equal([(vieja.Id, "Silicón del piloto", -3m), (nueva.Id, "Pegamento del piloto", -4m)],
            listas.Select(l => (l.Id, l.Renglones.Single().Descripcion, l.Renglones.Single().Diferencia)));
        var deLaVieja = await Leer<EstadoConteoDto>(await t.Celular.GetAsync(t.Ruta($"conteos/{vieja.Id}")));
        Assert.Equal((false, null, "No se aplicó: ya se había contado después."),
            (deLaVieja.Renglones[0].Aplicado, deLaVieja.Renglones[0].Eleventa, deLaVieja.Renglones[0].Nota));

        // Una tercera, contada ANTES de que se dijera «ya lo capturé» de la vieja: su silicón ya no se lleva (esa captura llegó con la
        // lectura como movimiento y no se puede separar de lo vendido).
        var tercera = Lista(t, DateTime.UtcNow.AddMinutes(-1), Piezas(q, 18));
        await Leer<EstadoConteoDto>(await MandarAsync(t, tercera));
        await Leer<EstadoConteoDto>(await CapturadoAsync(t, vieja.Id, t.Encargado.UsuarioId));
        revisar = await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{tercera.Id}")));
        Assert.Matches(@"^Después de contarlo se capturó en eleventa la diferencia de otra lista \(Celular de Luis, a las \d\d:\d\d\): vale eso\. "
            + @"Cuéntalo otra vez si hace falta\.$", revisar.Renglones[0].Superado);
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, tercera.Id, t.Encargado.UsuarioId, Queda(q, 18)));
        Assert.Equal((false, null), (aceptada.Renglones[0].Aplicado, aceptada.Renglones[0].Eleventa));
        Assert.Equal(nueva.Id, Assert.Single(await PorCapturarAsync(t)).Id);
        Assert.Equal((20m, 20m), (await HayAsync(t, p.VarianteId), await HayAsync(t, q.VarianteId)));
    }

    // ── «Ya contado hace poco» (dueño, 2026-12-09: «Solo el aviso»): al abrir una lista, lo que otra ya contó en los últimos 14 días ──

    /// <summary>La lista como la ve la caja al abrirla.</summary>
    private static async Task<ConteoPorRevisarDto> RevisarAsync(Tienda t, Guid conteo) =>
        await Leer<ConteoPorRevisarDto>(await t.Caja2.GetAsync(t.DeLaCaja2($"conteos-recibidos/{conteo}")));

    /// <summary>
    /// Una lista ya aceptada, como si se hubiera contado a otra hora (el celular no manda listas de hace más de 7 días): la de la lista
    /// y, si se dan, la propia de algunos de sus renglones (su último escaneo).
    /// </summary>
    private static async Task ContadaElAsync(Tienda t, Guid conteo, DateTime lista, params (Producto Producto, DateTime Suya)[] renglones)
    {
        await using var db = t.Servicio.Base();
        await db.ConteosDelCelular.Where(c => c.Id == conteo).ExecuteUpdateAsync(s => s.SetProperty(c => c.ContadoUtc, lista));
        foreach (var (producto, suya) in renglones)
            await db.ConteosDelCelularRenglones.Where(r => r.ConteoId == conteo && r.VarianteId == producto.VarianteId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ContadoUtc, (DateTime?)suya));
    }

    /// <summary>La hora como la dice la caja: «a las 10:42» si fue hoy (en México); si no, «el 21/11 a las 10:42».</summary>
    private static string HoraComoLaCaja(DateTime utc)
    {
        var local = HoraMexico.ALocal(utc);
        return local.Date == HoraMexico.ALocal(DateTime.UtcNow).Date ? $"a las {local:HH:mm}" : $"el {local:dd/MM} a las {local:HH:mm}";
    }

    [Fact]
    public async Task Al_abrirla_lo_que_otra_lista_ya_conto_dice_cuando_con_que_celular_y_lo_que_quedo_al_aceptarla()
    {
        await using var t = await TiendaAsync();
        var lapiz = await ProductoAsync(t, "Lápiz contado hace tres días", 20);
        var goma = await ProductoAsync(t, "Goma que no se había contado", 6);
        // La de antes: el celular mandó 10 lápices y en la caja lo cambiaron a 12 al aceptarla. Se contó hace 3 días.
        var antes = Lista(t, DateTime.UtcNow.AddMinutes(-10), Piezas(lapiz, 10));
        await Leer<EstadoConteoDto>(await MandarAsync(t, antes));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, antes.Id, t.Encargado.UsuarioId, Queda(lapiz, 12)));
        var haceTresDias = DateTime.UtcNow.AddDays(-3);
        await ContadaElAsync(t, antes.Id, haceTresDias);

        // La nueva trae el lápiz otra vez, y la goma: el lápiz dice lo que quedó al aceptar la otra (12), no lo que mandó el celular (10).
        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(lapiz, 15), Piezas(goma, 6));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        var revisar = await RevisarAsync(t, nueva.Id);
        Assert.Equal([($"Ya se contó {HoraComoLaCaja(haceTresDias)} con Celular de Luis: 12.", (string?)null), ((string?)null, (string?)null)],
            revisar.Renglones.Select(r => (r.YaContado, r.Superado)));

        // Solo avisa: aceptarla da lo de siempre. Contó 15 y había 12 (lo que dejó la otra): +3, y quedan 15.
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, nueva.Id, t.Encargado.UsuarioId, Queda(lapiz, 15), Queda(goma, 6)));
        Assert.Equal(("aceptada", 2), (aceptada.Estado, aceptada.Aplicados));
        Assert.Equal((15m, 6m), (await HayAsync(t, lapiz.VarianteId), await HayAsync(t, goma.VarianteId)));
        await using var db = t.Servicio.Base();
        Assert.Equal(3m, (await db.MovimientosInventario.AsNoTracking().SingleAsync(m => m.DocumentoId == nueva.Id && m.VarianteId == lapiz.VarianteId))
            .Cantidad.EnUnidades);
        Assert.False(await db.MovimientosInventario.AnyAsync(m => m.DocumentoId == nueva.Id && m.VarianteId == goma.VarianteId));
        Assert.Empty(await new RegistroInventario(db).VerificarExistenciasAsync());
    }

    [Fact]
    public async Task En_el_piloto_avisa_junto_a_lo_que_falta_capturar_y_no_cuenta_lo_que_nunca_se_aplico_en_eleventa()
    {
        var lectura = new LecturaDePrueba();
        await using var t = await PilotoAsync(lectura);
        var pegamento = await DeEleventaAsync(t, await ProductoAsync(t, "Pegamento contado antes", 20));
        var noEstaba = await ProductoAsync(t, "Cinta que no estaba en eleventa", 4);
        var noLoTomo = await DeEleventaAsync(t, await ProductoAsync(t, "Folder que eleventa no tomó", 20));
        // La de antes, hace 3 días: el pegamento quedó por capturar (−3), la cinta no estaba en eleventa y el folder, como lo deja el
        // puente cuando eleventa no lo toma. Después la cinta se dio de alta allá.
        var antes = Lista(t, DateTime.UtcNow.AddMinutes(-10), Piezas(pegamento, 17), Piezas(noEstaba, 4), Piezas(noLoTomo, 18));
        await Leer<EstadoConteoDto>(await MandarAsync(t, antes));
        var aceptada = await Leer<EstadoConteoDto>(await AceptarAsync(t, antes.Id, t.Encargado.UsuarioId, Queda(pegamento, 17), Queda(noEstaba, 4),
            Queda(noLoTomo, 18)));
        Assert.Equal(["por-capturar", null, "por-capturar"], aceptada.Renglones.Select(r => r.Eleventa));
        Assert.Equal(PapeleriaPos.Servicio.ApiConteosDelCelular.NoEstaEnEleventa, aceptada.Renglones[1].Nota);
        var haceTresDias = DateTime.UtcNow.AddDays(-3);
        await ContadaElAsync(t, antes.Id, haceTresDias);
        await using (var db = t.Servicio.Base())
            await db.ConteosDelCelularRenglones.Where(r => r.ConteoId == antes.Id && r.VarianteId == noLoTomo.VarianteId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Eleventa, (ConteoEnEleventa?)ConteoEnEleventa.PorRevisar));
        await DeEleventaAsync(t, noEstaba);

        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(pegamento, 16), Piezas(noEstaba, 3), Piezas(noLoTomo, 18));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        var revisar = await RevisarAsync(t, nueva.Id);
        Assert.Equal(PapeleriaPos.Servicio.ApiConteosDelCelular.SeCapturaEnEleventa, revisar.Eleventa);
        Assert.All(revisar.Renglones, r => Assert.Null(r.Superado));
        // El pegamento: el aviso de siempre (su diferencia por capturar) y además el de que ya se contó, con lo que quedó.
        Assert.Equal(($"Tiene una diferencia por capturar de otra lista (Celular de Luis, contada {HoraComoLaCaja(haceTresDias)}): al aceptar esta, aquella "
            + "ya no se captura.", $"Ya se contó {HoraComoLaCaja(haceTresDias)} con Celular de Luis: 17."), (revisar.Renglones[0].Aviso, revisar.Renglones[0].YaContado));
        // La cinta (no estaba en eleventa) y el folder (eleventa no lo tomó) nunca se aplicaron: no cuentan.
        Assert.Equal([((string?)null, (string?)null), ((string?)null, (string?)null)], revisar.Renglones.Skip(1).Select(r => (r.Aviso, r.YaContado)));

        // Solo avisa: aceptarla da lo de siempre. Todo queda por capturar contra lo que dice eleventa, y la de antes ya no se captura.
        await Leer<EstadoConteoDto>(await AceptarAsync(t, nueva.Id, t.Encargado.UsuarioId, Queda(pegamento, 16), Queda(noEstaba, 3), Queda(noLoTomo, 18)));
        var porCapturar = Assert.Single(await PorCapturarAsync(t));
        Assert.Equal(nueva.Id, porCapturar.Id);
        Assert.Equal([("Pegamento contado antes", -4m), ("Cinta que no estaba en eleventa", -1m), ("Folder que eleventa no tomó", -2m)],
            porCapturar.Renglones.Select(r => (r.Descripcion, r.Diferencia)));
        Assert.Equal((20m, 4m, 20m), (await HayAsync(t, pegamento.VarianteId), await HayAsync(t, noEstaba.VarianteId), await HayAsync(t, noLoTomo.VarianteId)));
    }

    [Fact]
    public async Task No_avisa_de_listas_rechazadas_o_que_esperan_de_lo_quitado_o_contado_despues_ni_de_otra_sucursal()
    {
        await using var t = await TiendaAsync();
        var rechazado = await ProductoAsync(t, "Marcador de la lista rechazada", 10);
        var esperando = await ProductoAsync(t, "Marcador de la lista que espera", 10);
        var quitado = await ProductoAsync(t, "Marcador quitado en la caja", 10);
        var ajustado = await ProductoAsync(t, "Marcador ajustado después de contarlo", 10);
        var deOtra = await ProductoAsync(t, "Marcador de otra sucursal", 10);
        var contado = await ProductoAsync(t, "Marcador contado antes", 10);
        var hace10 = DateTime.UtcNow.AddMinutes(-10);
        // Una rechazada y otra que todavía espera.
        var rechazada = Lista(t, hace10, Piezas(rechazado, 9));
        await Leer<EstadoConteoDto>(await MandarAsync(t, rechazada));
        await Leer<EstadoConteoDto>(await t.Caja2.PostAsJsonAsync(t.DeLaCaja2($"conteos-recibidos/{rechazada.Id}/rechazar"),
            new SolicitudRechazarConteo(t.Encargado.UsuarioId, null)));
        await Leer<EstadoConteoDto>(await MandarAsync(t, Lista(t, hace10, Piezas(esperando, 9))));
        // Una aceptada: uno se quitó en la caja, otro tuvo un ajuste después de contarlo (vale el ajuste) y el último sí se aplicó.
        var aceptada = Lista(t, hace10, Piezas(quitado, 9), Piezas(ajustado, 9), Piezas(contado, 9));
        await Leer<EstadoConteoDto>(await MandarAsync(t, aceptada));
        await MoverAsync(t, ajustado.VarianteId, TipoMovimiento.Ajuste, -1, DateTime.UtcNow.AddMinutes(-8), nameof(AjusteInventario));
        var resultado = await Leer<EstadoConteoDto>(await AceptarAsync(t, aceptada.Id, t.Encargado.UsuarioId, Queda(ajustado, 9), Queda(contado, 9)));
        Assert.Equal([((decimal?)null, false), (9m, false), (9m, true)], resultado.Renglones.Select(r => (r.Aceptado, r.Aplicado)));
        // Y una aceptada en otra sucursal.
        var otra = Lista(t, hace10, Piezas(deOtra, 9));
        await Leer<EstadoConteoDto>(await MandarAsync(t, otra));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, otra.Id, t.Encargado.UsuarioId, Queda(deOtra, 9)));
        await using (var db = t.Servicio.Base())
        {
            var sucursal = new Sucursal { Clave = "S2", Nombre = "Sucursal de prueba" };
            db.Sucursales.Add(sucursal);
            await db.SaveChangesAsync();
            await db.ConteosDelCelular.Where(c => c.Id == otra.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.SucursalId, sucursal.Id));
        }

        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(rechazado, 8), Piezas(esperando, 8), Piezas(quitado, 8), Piezas(ajustado, 8),
            Piezas(deOtra, 8), Piezas(contado, 8));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        var revisar = await RevisarAsync(t, nueva.Id);
        Assert.All(revisar.Renglones, r => Assert.Null(r.Superado));
        Assert.Equal([null, null, null, null, null, $"Ya se contó {HoraComoLaCaja(hace10)} con Celular de Luis: 9."], revisar.Renglones.Select(r => r.YaContado));
    }

    [Fact]
    public async Task Lo_que_ya_se_conto_despues_dice_eso_como_siempre_y_no_lleva_el_aviso()
    {
        await using var t = await TiendaAsync();
        var despues = await ProductoAsync(t, "Carpeta contada después en otra lista", 10);
        var antes = await ProductoAsync(t, "Carpeta contada antes en otra lista", 10);
        // Antes de esta (hace 20 minutos) se contaron las dos; después (hace 5), otra vez la primera. Las dos se aceptaron.
        var vieja = Lista(t, DateTime.UtcNow.AddMinutes(-20), Piezas(despues, 9), Piezas(antes, 9));
        await Leer<EstadoConteoDto>(await MandarAsync(t, vieja));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, vieja.Id, t.Encargado.UsuarioId, Queda(despues, 9), Queda(antes, 9)));
        var esta = Lista(t, DateTime.UtcNow.AddMinutes(-10), Piezas(despues, 8), Piezas(antes, 8));
        await Leer<EstadoConteoDto>(await MandarAsync(t, esta));
        var nueva = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(despues, 7));
        await Leer<EstadoConteoDto>(await MandarAsync(t, nueva));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, nueva.Id, t.Encargado.UsuarioId, Queda(despues, 7)));

        // La primera ya no se aplica: dice que se contó después, y no lleva el aviso de la vieja aunque también la contó antes.
        var revisar = await RevisarAsync(t, esta.Id);
        Assert.Equal([($"Ya se contó después con Celular de Luis, {HoraComoLaCaja(nueva.ContadoUtc!.Value)}: vale ese.", (string?)null),
                ((string?)null, $"Ya se contó {HoraComoLaCaja(vieja.ContadoUtc!.Value)} con Celular de Luis: 9.")],
            revisar.Renglones.Select(r => (r.Superado, r.YaContado)));
    }

    [Fact]
    public async Task De_dos_listas_que_ya_lo_contaron_sale_la_que_se_conto_al_final()
    {
        await using var t = await TiendaAsync();
        var cuaderno = await ProductoAsync(t, "Cuaderno contado dos veces", 20);
        // Llega primero la contada al final (hace 15 minutos, 9) y luego la de antes (hace 20, 8). Se acepta primero la de antes, así
        // que las dos se aplicaron.
        var alFinal = Lista(t, DateTime.UtcNow.AddMinutes(-15), Piezas(cuaderno, 9));
        var primero = Lista(t, DateTime.UtcNow.AddMinutes(-20), Piezas(cuaderno, 8));
        await Leer<EstadoConteoDto>(await MandarAsync(t, alFinal));
        await Leer<EstadoConteoDto>(await MandarAsync(t, primero));
        Assert.True((await Leer<EstadoConteoDto>(await AceptarAsync(t, primero.Id, t.Encargado.UsuarioId, Queda(cuaderno, 8)))).Renglones[0].Aplicado);
        Assert.True((await Leer<EstadoConteoDto>(await AceptarAsync(t, alFinal.Id, t.Encargado.UsuarioId, Queda(cuaderno, 9)))).Renglones[0].Aplicado);

        var esta = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(cuaderno, 10));
        await Leer<EstadoConteoDto>(await MandarAsync(t, esta));
        Assert.Equal($"Ya se contó {HoraComoLaCaja(alFinal.ContadoUtc!.Value)} con Celular de Luis: 9.", Assert.Single((await RevisarAsync(t, esta.Id)).Renglones).YaContado);
    }

    /// <summary>
    /// Los 14 días (de 24 horas, el borde cuenta) se miden con la hora de cada renglón, de los dos lados: la de su último escaneo o, sin
    /// ella, la de su lista. Esta lista se cerró hace 10 minutos y algunos de sus productos se escanearon 2 horas antes.
    /// </summary>
    [Fact]
    public async Task Los_14_dias_se_miden_con_la_hora_de_cada_renglon_de_los_dos_lados()
    {
        await using var t = await TiendaAsync();
        var justo = await ProductoAsync(t, "Clip contado justo 14 días antes", 10);
        var unMinutoMas = await ProductoAsync(t, "Clip contado 14 días y un minuto antes", 10);
        var suRenglon = await ProductoAsync(t, "Clip fuera por la hora de su renglón", 10);
        var suLista = await ProductoAsync(t, "Clip dentro por la hora de su lista", 10);
        var antesDelBorde = await ProductoAsync(t, "Clip de una lista anterior al borde de esta", 10);
        var cerroDespues = await ProductoAsync(t, "Clip de una lista que se cerró después de esta", 10);
        var vieja = Lista(t, DateTime.UtcNow.AddMinutes(-30), Piezas(justo, 1), Piezas(unMinutoMas, 2), Piezas(suRenglon, 3), Piezas(suLista, 4));
        await Leer<EstadoConteoDto>(await MandarAsync(t, vieja));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, vieja.Id, t.Encargado.UsuarioId, Queda(justo, 1), Queda(unMinutoMas, 2), Queda(suRenglon, 3),
            Queda(suLista, 4)));
        var anterior = Lista(t, DateTime.UtcNow.AddMinutes(-30), Piezas(antesDelBorde, 5));
        await Leer<EstadoConteoDto>(await MandarAsync(t, anterior));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, anterior.Id, t.Encargado.UsuarioId, Queda(antesDelBorde, 5)));

        var cerrada = DateTime.UtcNow.AddMinutes(-10);
        var escaneado = cerrada.AddHours(-2);
        var esta = Lista(t, cerrada, Piezas(justo, 1) with { ContadoUtc = escaneado }, Piezas(unMinutoMas, 2) with { ContadoUtc = escaneado },
            Piezas(suRenglon, 3), Piezas(suLista, 4), Piezas(antesDelBorde, 5) with { ContadoUtc = escaneado }, Piezas(cerroDespues, 6) with { ContadoUtc = escaneado });
        await Leer<EstadoConteoDto>(await MandarAsync(t, esta));
        await using (var db = t.Servicio.Base())
        {
            // Las horas como se guardaron, para medir los bordes al minuto.
            var guardada = await db.ConteosDelCelular.AsNoTracking().Include(c => c.Renglones).SingleAsync(c => c.Id == esta.Id);
            (cerrada, escaneado) = (guardada.ContadoUtc, guardada.Renglones.Single(r => r.VarianteId == justo.VarianteId).ContadoUtc!.Value);
            Assert.Equal(TimeSpan.FromHours(2), cerrada - escaneado);
        }
        var dias = TimeSpan.FromDays(14);
        // La vieja se cerró 14 días menos 2 horas antes que esta. Su clip «justo» se escaneó 14 días justos antes que el de esta (sale);
        // el siguiente, un minuto antes de eso (no sale); el de «su renglón», 14 días y un minuto antes que esta, aunque su lista quede
        // dentro (no sale); el de «su lista» no trae hora propia y vale la de su lista (sale).
        var viejaSeCerro = cerrada - dias + TimeSpan.FromHours(2);
        await ContadaElAsync(t, vieja.Id, viejaSeCerro, (justo, escaneado - dias), (unMinutoMas, escaneado - dias - TimeSpan.FromMinutes(1)),
            (suRenglon, cerrada - dias - TimeSpan.FromMinutes(1)));
        // La anterior se cerró una hora antes de los 14 días de la hora de esta lista, pero dentro de los del renglón de esta (escaneado 2
        // horas antes): la consulta no la puede dejar fuera por la hora de esta lista.
        var anteriorSeCerro = escaneado - dias + TimeSpan.FromHours(1);
        await ContadaElAsync(t, anterior.Id, anteriorSeCerro);
        // Una que se cerró después que esta (hace 5 minutos), con su clip escaneado una hora antes que el de esta: se contó antes (sale, con
        // la hora de su renglón), aunque su lista sea más nueva.
        var despues = Lista(t, DateTime.UtcNow.AddMinutes(-5), Piezas(cerroDespues, 6) with { ContadoUtc = escaneado.AddHours(-1) });
        await Leer<EstadoConteoDto>(await MandarAsync(t, despues));
        await Leer<EstadoConteoDto>(await AceptarAsync(t, despues.Id, t.Encargado.UsuarioId, Queda(cerroDespues, 6)));

        var revisar = await RevisarAsync(t, esta.Id);
        Assert.All(revisar.Renglones, r => Assert.Null(r.Superado));
        Assert.Equal([
                $"Ya se contó {HoraComoLaCaja(escaneado - dias)} con Celular de Luis: 1.",
                null,
                null,
                $"Ya se contó {HoraComoLaCaja(viejaSeCerro)} con Celular de Luis: 4.",
                $"Ya se contó {HoraComoLaCaja(anteriorSeCerro)} con Celular de Luis: 5.",
                $"Ya se contó {HoraComoLaCaja(escaneado.AddHours(-1))} con Celular de Luis: 6.",
            ],
            revisar.Renglones.Select(r => r.YaContado));
    }

    /// <summary>
    /// A5-O04: cuando dos listas del celular pendientes de revisar en la sucursal cuentan el mismo producto, al abrir cualquiera
    /// se avisa visiblemente que ese producto también viene en la otra lista (sin sumarlas entre sí); al rechazarse o aceptarse
    /// la otra lista, deja de avisar como pendiente.
    /// </summary>
    [Fact]
    public async Task Si_dos_listas_pendientes_cuentan_el_mismo_producto_avisa_al_revisarlas()
    {
        await using var t = await TiendaAsync();
        var compartido = await ProductoAsync(t, "Cuaderno contado en dos celulares", 20);
        var unico = await ProductoAsync(t, "Regla de un solo celular", 10);

        // Otro celular en la misma sucursal manda su lista a la Caja 2.
        var otro = t.Servicio.Fabrica.CreateClient();
        var altaOtro = await Leer<AltaCajaDto>(await otro.PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", t.SucursalId, null, "Celular de Ana", "CA", "Moto G")));
        otro.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, altaOtro.Llave);

        var hora1 = DateTime.UtcNow.AddMinutes(-12);
        var hora2 = DateTime.UtcNow.AddMinutes(-6);
        var lista1 = Lista(t, hora1, Piezas(compartido, 7), Piezas(unico, 4));
        var lista2 = new SolicitudMandarConteo(Guid.NewGuid(), t.Caja2Dto.Id, hora2, t.Cajero.UsuarioId, [Piezas(compartido, 5)]);
        await Leer<EstadoConteoDto>(await MandarAsync(t, lista1));
        await Leer<EstadoConteoDto>(await otro.PostAsJsonAsync($"api/cajas/{altaOtro.Caja.Id}/mandar-conteo", lista2));

        var rev1 = await RevisarAsync(t, lista1.Id);
        Assert.Equal([$"Este producto también viene en la lista de Celular de Ana (Cajero de prueba): 5, {HoraComoLaCaja(hora2).TrimStart('a', ' ', 'l', 's')}.", null],
            rev1.Renglones.Select(r => r.EnOtraLista is { } s ? s.Replace("a las ", "") : null));
        Assert.Contains("Este producto también viene en la lista de Celular de Ana (Cajero de prueba)", rev1.Renglones[0].EnOtraLista!);
        Assert.Null(rev1.Renglones[1].EnOtraLista);

        var rev2 = await RevisarAsync(t, lista2.Id);
        Assert.Contains("Este producto también viene en la lista de Celular de Luis: 7", Assert.Single(rev2.Renglones).EnOtraLista!);

        // Al aceptar la lista 1, ya no es pendiente: al abrir la lista 2 deja de decir EnOtraLista y pasa a YaContado.
        await Leer<EstadoConteoDto>(await AceptarAsync(t, lista1.Id, t.Encargado.UsuarioId, Queda(compartido, 7), Queda(unico, 4)));
        var rev2Despues = await RevisarAsync(t, lista2.Id);
        var r2 = Assert.Single(rev2Despues.Renglones);
        Assert.Null(r2.EnOtraLista);
        Assert.NotNull(r2.YaContado);
    }
}
