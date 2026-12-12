using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Recibir mercancía en el POS con eleventa activo, de punta a punta (docs/propuestas/recibir-mercancia-con-eleventa.md, R2), con un eleventa de
/// verdad (el Firebird de prueba), la lectura y la bandeja de verdad: con el «Interruptor con eleventa» prendido (terminar el puente, sección 6;
/// antes, «Recibir mercancía en el POS»), lo agregado aquí sube la existencia ya y la bandeja lo escribe en eleventa como su F4; la lectura no lo
/// deshace ni lo duplica; lo que no entra queda por revisar con su aviso, sin bajar la existencia de aquí, hasta que alguien decide. Los datos
/// son inventados.
/// </summary>
public sealed class RecibirConEleventaApiTests
{
    private const int Pluma = 10;
    private const int Cuaderno = 11;

    private sealed record Tienda(EleventaDePrueba E, ServicioDePrueba Servicio, HttpClient Http, CajaDto Caja, SesionDto Dueno, SesionDto Cajero,
        Dictionary<int, Guid> Variantes) : IAsyncDisposable
    {
        public Guid De(int producto) => Variantes[producto];

        public async ValueTask DisposeAsync()
        {
            await Servicio.DisposeAsync();
            await E.DisposeAsync();
        }
    }

    /// <summary>El piloto completo (lee y escribe) con la pluma (50 a $4) y el cuaderno (12 a $18.50), en «Costo Promedio».</summary>
    private static async Task<Tienda> TiendaAsync(bool recibir = true, bool escribir = true)
    {
        var (e, _) = await EleventaAsync();
        await e.ProductoAsync(Cuaderno, "CUAD-PRO", "Cuaderno profesional", depto: 5, costo: 18.5, precio: 30, existencia: 12);
        await e.EjecutarAsync("CREATE TABLE CONFIGURACION (ID TLLAVE NOT NULL, PARAMETRO TCADENALARGA, CAJA_ID TLLAVE, VALOR BLOB SUB_TYPE 0 SEGMENT SIZE 80, PRIMARY KEY (ID))");
        await e.EjecutarAsync("INSERT INTO CONFIGURACION (ID, PARAMETRO, CAJA_ID, VALOR) VALUES (31, 'inventarios.metodo_costo', -1, @v)",
            ("v", System.Text.Encoding.Latin1.GetBytes(EnvioEleventa.CostoPromedio)));
        await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");
        // Con la opción de la PC para el catálogo: sin ella el interruptor con eleventa no se prende.
        var ajustes = Ajustes(e.Servidor, leer: true).Select(a => a.Item1 == "Eleventa:Escribir" ? (a.Item1, escribir ? "true" : "false") : a)
            .Append(("Eleventa:CatalogoDesdeElPos", "true")).ToArray();
        var servicio = await ServicioDePrueba.CrearAsync(ajustes);
        await MapearAsync(servicio);
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        await EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!, x => x.Lecturas >= 1 && x.Bien);
        await LeerEleventaAsync(http);
        Dictionary<int, Guid> variantes;
        await using (var db = servicio.Base())
            variantes = (await db.MapeosImportacion.AsNoTracking().Where(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Variante)).ToListAsync())
                .Where(m => m.IdOrigen is "10" or "11").ToDictionary(m => int.Parse(m.IdOrigen), m => m.IdNuevo);
        var t = new Tienda(e, servicio, http, caja, dueno, cajero, variantes);
        if (recibir)
            Assert.Equal(EstadoDelInterruptor.Prendido, (await PrenderAsync(t, t.Dueno)).Estado);
        return t;
    }

    /// <summary>El interruptor con eleventa, prendido desde «Agregar inventario» (con la lectura de antes, de verdad).</summary>
    private static Task<HttpResponseMessage> PrenderConRespuestaAsync(Tienda t, SesionDto quien,
        PantallaDelInterruptor pantalla = PantallaDelInterruptor.AgregarInventario) =>
        t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/prender", new SolicitudPrenderInterruptor(quien.UsuarioId, pantalla));

    private static async Task<InterruptorDto> PrenderAsync(Tienda t, SesionDto quien) => await Leer<InterruptorDto>(await PrenderConRespuestaAsync(t, quien));

    private static async Task<InterruptorDto> ApagarAsync(Tienda t) =>
        await Leer<InterruptorDto>(await t.Http.PostAsJsonAsync($"api/cajas/{t.Caja.Id}/interruptor/apagar", new SolicitudApagarInterruptor(t.Dueno.UsuarioId, true)));

    private static async Task LeerEleventaAsync(HttpClient http)
    {
        var antes = (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!.Lecturas;
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/leer", null)).StatusCode);
        var despues = await EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!, x => x.Lecturas > antes);
        Assert.True(despues.Lecturas > antes && despues.Bien, despues.Error);
    }

    /// <summary>Inventario › Agregar inventario, del dueño (ve los costos): <paramref name="piezas"/> a <paramref name="costo"/> centavos cada una.</summary>
    private static Task<HttpResponseMessage> AgregarAsync(Tienda t, int producto, int piezas, long costo) =>
        t.Http.PostAsJsonAsync("api/inventario/agregar",
            new SolicitudAgregarInventario(Guid.NewGuid(), t.Dueno.UsuarioId, t.Caja.SucursalId, t.De(producto), piezas * 1000L, costo, t.Caja.Id));

    /// <summary>
    /// Lo mismo que <see cref="AgregarAsync"/>, pero sin pedir la vuelta de la bandeja: la recepción se queda pendiente hasta que la prueba la manda
    /// (<see cref="MandarAsync"/>). «Agregar inventario» pide la vuelta enseguida, y una prueba que revisa algo con la recepción todavía en la
    /// bandeja (y que no puede tomar el candado de la bandeja, porque la lectura también lo usa) competiría con ella.
    /// </summary>
    private static async Task<AgregadoDto> AgregarSinPedirLaVueltaAsync(Tienda t, int producto, int piezas, long costo)
    {
        await using var db = t.Servicio.BaseConInterruptor();
        return await new RegistroAgregarInventario(db, lecturaDeEleventa: true, aEleventa: true).AgregarAsync(
            new SolicitudAgregarInventario(Guid.NewGuid(), t.Dueno.UsuarioId, t.Caja.SucursalId, t.De(producto), piezas * 1000L, costo, t.Caja.Id));
    }

    /// <summary>Pide una vuelta de la bandeja y espera a que esa recepción ya no esté pendiente (o espere con algo que decir).</summary>
    private static async Task<EnvioAEleventa> MandarAsync(Tienda t, Guid envio)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await t.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        return await EsperarAsync(async () =>
        {
            await using var db = t.Servicio.Base();
            return await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio);
        }, e => e.Estado != EstadoEnvioEleventa.Pendiente || e.Error is not null);
    }

    private static async Task<Guid> UltimaRecepcionAsync(Tienda t)
    {
        await using var db = t.Servicio.Base();
        return await db.EnviosAEleventa.AsNoTracking().Where(e => e.Tipo == TipoEnvioEleventa.Recepcion).OrderByDescending(e => e.CreadoUtc).Select(e => e.Id).FirstAsync();
    }

    private static async Task<decimal> HayAsync(Tienda t, int producto)
    {
        await using var db = t.Servicio.Base();
        return (await db.Existencias.AsNoTracking().SingleAsync(x => x.VarianteId == t.De(producto))).Cantidad.EnUnidades;
    }

    private static async Task<int> MovimientosDeLaLecturaAsync(Tienda t, int producto)
    {
        await using var db = t.Servicio.Base();
        return await db.MovimientosInventario.CountAsync(m => m.VarianteId == t.De(producto) && m.DocumentoTipo == OrigenDelMovimiento.LecturaEleventa);
    }

    private static async Task<double> EnEleventaAsync(Tienda t, int producto) =>
        Convert.ToDouble(await t.E.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = @p", ("p", producto)));

    private static async Task<int> RecibosAsync(Tienda t) => Convert.ToInt32(await t.E.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS"));

    private static async Task<List<string>> AvisosAsync(Tienda t)
    {
        await using var db = t.Servicio.Base();
        return await new RegistroAvisos(db).VigentesAsync(t.Caja.SucursalId, t.Caja.Id) is var vigentes
            ? vigentes.Where(a => a.Clave.StartsWith(RecepcionesParaEleventa.ClaveDelAviso, StringComparison.Ordinal)).Select(a => $"{a.Titulo}. {a.Texto}").ToList()
            : [];
    }

    [FactConFirebird]
    public async Task Lo_agregado_aqui_queda_en_eleventa_como_su_F4_y_la_lectura_no_lo_deshace_ni_lo_duplica()
    {
        await using var t = await TiendaAsync();

        var deLaLectura = await MovimientosDeLaLecturaAsync(t, Cuaderno);
        await AgregarSinPedirLaVueltaAsync(t, Cuaderno, 5, 2000);
        var envio = await UltimaRecepcionAsync(t);
        // La existencia de aquí sube ya. Mientras la recepción espera, la lectura la cuenta como «lo que esta caja movió»: no la regresa a 12.
        Assert.Equal(17m, await HayAsync(t, Cuaderno));
        await LeerEleventaAsync(t.Http);
        Assert.Equal((17m, 12d), (await HayAsync(t, Cuaderno), await EnEleventaAsync(t, Cuaderno)));

        var mandado = await MandarAsync(t, envio);

        // En eleventa, como su F4: un recibo con su folio, la existencia y el costo promedio ((12 × 18.50 + 5 × 20) / 17).
        Assert.Equal((EstadoEnvioEleventa.Enviada, 831), (mandado.Estado, mandado.IdEleventa));
        Assert.Equal((1, 17d), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno)));
        Assert.Equal(18.9412f, Convert.ToSingle(await t.E.ValorAsync("SELECT PCOSTO FROM PRODUCTOS WHERE ID = 11")));
        await using (var db = t.Servicio.Base())
        {
            var renglon = await db.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == envio);
            Assert.Equal((831, Cuaderno), (renglon.ReciboEleventa, renglon.ProductoEleventa));
            Assert.Equal(HoraMexico.ALocal(renglon.MarcaUtc), (DateTime)(await t.E.ValorAsync("SELECT RECIBIDO_EN FROM INVENTARIO_RECIBOS WHERE ID = 831"))!);
        }
        // Ya entró: la lectura no encuentra diferencia y no deja ningún movimiento propio (ni antes, ni después).
        await LeerEleventaAsync(t.Http);
        Assert.Equal((17m, deLaLectura), (await HayAsync(t, Cuaderno), await MovimientosDeLaLecturaAsync(t, Cuaderno)));
        Assert.Empty(await AvisosAsync(t));
    }

    [FactConFirebird]
    public async Task Apagado_recibir_sigue_cerrado_y_lo_prende_quien_tiene_el_permiso_de_la_pantalla()
    {
        await using var t = await TiendaAsync(recibir: false);

        // Apagado: la caja principal no agrega, y lo dice con su código (la pantalla ofrece prenderlo; M8).
        var cerrado = await AgregarAsync(t, Cuaderno, 5, 2000);
        Assert.Equal(HttpStatusCode.Conflict, cerrado.StatusCode);
        Assert.Equal(TextosDelInterruptor.CodigoApagado, (await cerrado.Content.ReadFromJsonAsync<ErrorDto>())!.Codigo);
        Assert.False((await t.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);
        // El cajero no tiene «Productos, precios y etiquetas»: desde Productos no lo prende.
        Assert.Equal(HttpStatusCode.Forbidden, (await PrenderConRespuestaAsync(t, t.Cajero, PantallaDelInterruptor.Productos)).StatusCode);

        // Desde «Agregar inventario» lo prende quien puede agregar inventario (respuesta 4 del dueño): también el cajero.
        Assert.Equal(EstadoDelInterruptor.Prendido, (await Leer<InterruptorDto>(await PrenderConRespuestaAsync(t, t.Cajero))).Estado);
        Assert.True((await t.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        await using var db = t.Servicio.Base();
        Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.UsuarioId == t.Cajero.UsuarioId).Select(b => b.Detalle).ToListAsync(),
            d => d.StartsWith("Interruptor con eleventa · prendido · en «Agregar inventario»", StringComparison.Ordinal));
        // Los ajustes siguen cerrados: es otro candado.
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, (await t.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.Inventario);
    }

    [FactConFirebird]
    public async Task Con_el_puente_sin_escribir_el_interruptor_no_se_prende_y_recibir_sigue_cerrado()
    {
        await using var t = await TiendaAsync(recibir: false, escribir: false);

        Assert.Contains("no le escribe a eleventa", await RechazoAsync(await PrenderConRespuestaAsync(t, t.Dueno)));
        var cerrado = await AgregarAsync(t, Cuaderno, 5, 2000);

        Assert.False(cerrado.IsSuccessStatusCode);
        Assert.False((await t.Http.GetFromJsonAsync<TrastiendaEnElPilotoDto>("api/catalogo/piloto"))!.SeRecibeAqui);
        Assert.Equal(12m, await HayAsync(t, Cuaderno));
    }

    [FactConFirebird]
    public async Task Si_se_apaga_el_interruptor_la_recepcion_que_ya_estaba_en_la_bandeja_llega_igual()
    {
        await using var t = await TiendaAsync();
        // Con el candado de la bandeja: la vuelta que pide «Agregar inventario» espera a que el interruptor ya esté apagado.
        Guid envio;
        using (await t.Servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.EnvioVentasEleventa>().CandadoAsync(default))
        {
            await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
            envio = await UltimaRecepcionAsync(t);
            // Con la recepción esperando, apagarlo lo deja terminando de mandar (N2): la sostiene.
            var apagado = await ApagarAsync(t);
            Assert.Equal((EstadoDelInterruptor.TerminandoDeMandar, 1), (apagado.Estado, apagado.Faltan));
        }

        // Lo que está en la bandeja se manda siempre (terminar el puente, sección 5, G2 a): el interruptor solo decide si se recibe aquí.
        var mandada = await EsperarAsync(() => MandarAsync(t, envio), e => e.Estado == EstadoEnvioEleventa.Enviada);

        Assert.Equal(EstadoEnvioEleventa.Enviada, mandada.Estado);
        Assert.Equal((1, 17d, 17m), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno), await HayAsync(t, Cuaderno)));
        // Ya llegó: en la siguiente revisión se apaga del todo.
        await t.Servicio.Interruptor().RevisarAsync();
        Assert.Equal(EstadoDelInterruptor.Apagado, t.Servicio.Interruptor().Estado);
    }

    [FactConFirebird]
    public async Task Lo_que_eleventa_no_toma_queda_por_revisar_con_su_aviso_sin_bajar_la_existencia_hasta_que_alguien_decide()
    {
        await using var t = await TiendaAsync();
        // Un kit en eleventa: no se sabe qué hace F4 con él (se observa).
        await t.E.EjecutarAsync("UPDATE PRODUCTOS SET ES_KIT = 't' WHERE ID = 11");
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        var envio = await UltimaRecepcionAsync(t);

        var porRevisar = await MandarAsync(t, envio);

        Assert.Equal(EstadoEnvioEleventa.PorRevisar, porRevisar.Estado);
        Assert.Contains("«Cuaderno profesional» es un kit en eleventa", porRevisar.Error);
        var aviso = Assert.Single(await AvisosAsync(t));
        Assert.Contains("no entró a eleventa", aviso);
        Assert.Contains("«Cuaderno profesional»", aviso);
        // La mercancía ya está en el anaquel: la lectura no baja la existencia de aquí a la de eleventa.
        await LeerEleventaAsync(t.Http);
        Assert.Equal((17m, 12d, 0), (await HayAsync(t, Cuaderno), await EnEleventaAsync(t, Cuaderno), await RecibosAsync(t)));
        // La pantalla del puente la enseña con sus productos.
        var pantalla = await t.Http.GetFromJsonAsync<PuenteEleventaDto>("api/eleventa/pantalla");
        Assert.Equal([t.De(Cuaderno)], pantalla!.PorRevisar.Single(p => p.EnvioId == envio).Recepcion!.Select(p => p.VarianteId));

        // Quien no tiene «Recibir con factura: modificar lo que llegó» no decide.
        Assert.Equal(HttpStatusCode.Forbidden, (await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/no-va",
            new SolicitudRevision(t.Cajero.UsuarioId, null))).StatusCode);
        // «No va a eleventa»: deja de contarla, el aviso se va y la siguiente lectura baja la existencia de aquí a la de eleventa.
        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/no-va", new SolicitudRevision(t.Dueno.UsuarioId, null)));
        Assert.Empty(await AvisosAsync(t));
        await LeerEleventaAsync(t.Http);
        Assert.Equal(12m, await HayAsync(t, Cuaderno));
        await using var db = t.Servicio.Base();
        Assert.Equal(EstadoEnvioEleventa.Descartada, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio)).Estado);
        Assert.Contains(await db.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.ModificarRecepcionConFactura).Select(b => b.Detalle).ToListAsync(),
            d => d.StartsWith("Decidió que no va a eleventa: Recepción de «Cuaderno profesional»", StringComparison.Ordinal));
    }

    [FactConFirebird]
    public async Task Reintentar_despues_de_arreglarlo_en_eleventa_la_escribe_una_sola_vez()
    {
        await using var t = await TiendaAsync();
        await t.E.EjecutarAsync("UPDATE PRODUCTOS SET ES_KIT = 't' WHERE ID = 11");
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        var envio = await UltimaRecepcionAsync(t);
        Assert.Equal(EstadoEnvioEleventa.PorRevisar, (await MandarAsync(t, envio)).Estado);

        await t.E.EjecutarAsync("UPDATE PRODUCTOS SET ES_KIT = 'f' WHERE ID = 11");
        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/reintentar", new SolicitudRevision(t.Dueno.UsuarioId, null)));

        Assert.Equal(EstadoEnvioEleventa.Enviada, (await EsperarAsync(() => MandarAsync(t, envio), e => e.Estado != EstadoEnvioEleventa.Pendiente)).Estado);
        Assert.Equal((1, 17d), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno)));
        Assert.Empty(await AvisosAsync(t));
    }

    [FactConFirebird]
    public async Task Quitar_un_producto_que_eleventa_borro_lo_deja_solo_aqui_y_lo_demas_entra_al_reintentar()
    {
        await using var t = await TiendaAsync();
        // Una recepción de dos productos (como una compra cerrada), puesta en la bandeja como la pone el POS.
        Guid envio;
        await using (var db = t.Servicio.Base())
        {
            var compra = new PapeleriaPos.Nucleo.Inventario.Compra
            {
                SucursalId = t.Caja.SucursalId, ProveedorId = (await db.Proveedores.FirstAsync()).Id, Folio = 900, RecibioId = t.Dueno.UsuarioId,
                AbiertaUtc = DateTime.UtcNow,
            };
            db.Compras.Add(compra);
            var variantes = await db.Variantes.Where(v => v.Id == t.De(Pluma) || v.Id == t.De(Cuaderno)).ToDictionaryAsync(v => v.Id);
            envio = (await RecibirConEleventa.EncolarAsync(db, compra.Id, null,
                [new(variantes[t.De(Pluma)], Cantidad.Piezas(10), 4500), new(variantes[t.De(Cuaderno)], Cantidad.Piezas(5), 10000)], DateTime.UtcNow))!.Id;
            await db.SaveChangesAsync();
        }
        await t.E.EjecutarAsync("UPDATE PRODUCTOS SET ELIMINADO_EN = CURRENT_TIMESTAMP WHERE ID = 10");
        var porRevisar = await MandarAsync(t, envio);
        Assert.Equal(EstadoEnvioEleventa.PorRevisar, porRevisar.Estado);
        Assert.Contains("eleventa borró «Pluma punto fino»", porRevisar.Error);

        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/quitar/{t.De(Pluma)}",
            new SolicitudRevision(t.Dueno.UsuarioId, "eleventa ya no lo tiene")));
        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/reintentar", new SolicitudRevision(t.Dueno.UsuarioId, null)));

        Assert.Equal(EstadoEnvioEleventa.Enviada, (await EsperarAsync(() => MandarAsync(t, envio), e => e.Estado != EstadoEnvioEleventa.Pendiente)).Estado);
        Assert.Equal((1, 17d, 50d), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno), await EnEleventaAsync(t, Pluma)));
        await using var otra = t.Servicio.Base();
        var bitacora = await otra.Bitacora.AsNoTracking().Where(b => b.Accion == AccionControlada.ModificarRecepcionConFactura).Select(b => b.Detalle).ToListAsync();
        Assert.Contains(bitacora, d => d.StartsWith("Quitó «Pluma punto fino", StringComparison.Ordinal) && d.Contains("» de Recepción de la compra C-900", StringComparison.Ordinal) && d.EndsWith("eleventa ya no lo tiene", StringComparison.Ordinal));
    }

    [FactConFirebird]
    public async Task Si_eleventa_se_restaura_la_recepcion_perdida_queda_por_revisar_y_la_existencia_de_aqui_se_queda()
    {
        await using var t = await TiendaAsync();
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        var envio = await UltimaRecepcionAsync(t);
        Assert.Equal(EstadoEnvioEleventa.Enviada, (await MandarAsync(t, envio)).Estado);

        // Eleventa regresa a un respaldo de antes de la recepción: ya no está, la existencia volvió a 12 y su contador regresó.
        await t.E.EjecutarAsync("DELETE FROM INVENTARIO_HISTORIAL WHERE RECIBO_INVENTARIO_ID = 831");
        await t.E.EjecutarAsync("DELETE FROM INVENTARIO_RECIBOS_DETALLE WHERE INVENTARIO_RECIBO_ID = 831");
        await t.E.EjecutarAsync("DELETE FROM INVENTARIO_RECIBOS WHERE ID = 831");
        await t.E.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 12 WHERE PRODUCTO_ID = 11");
        await t.E.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");

        // La lectura lo ve (el contador de los recibos regresó) y el puente se detiene.
        await EsperarAsync(async () =>
        {
            await t.Http.PostAsync("api/eleventa/leer", null);
            await using var db = t.Servicio.Base();
            return await db.Set<DetencionDelPuente>().AsNoTracking().Where(d => d.ReanudadoUtc == null).Select(d => d.Pruebas).FirstOrDefaultAsync();
        }, p => p is not null && p.Contains("los números de las recepciones de inventario regresaron"));

        await Leer<PuenteEleventaDto>(await t.Http.PostAsJsonAsync("api/eleventa/reanudar", new SolicitudReanudarPuente(t.Dueno.UsuarioId, t.Caja.Id, null)));

        await using (var db = t.Servicio.Base())
        {
            var perdida = await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio);
            Assert.Equal((EstadoEnvioEleventa.PorRevisar, RecepcionesParaEleventa.SePerdio), (perdida.Estado, perdida.Error));
            Assert.Null((await db.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == envio)).ReciboEleventa);
        }
        Assert.Single(await AvisosAsync(t));
        await LeerEleventaAsync(t.Http);
        Assert.Equal(17m, await HayAsync(t, Cuaderno));

        // Reintentarla la escribe otra vez, una sola vez, con la misma marca.
        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/reintentar", new SolicitudRevision(t.Dueno.UsuarioId, null)));
        Assert.Equal(EstadoEnvioEleventa.Enviada, (await EsperarAsync(() => MandarAsync(t, envio), e => e.Estado != EstadoEnvioEleventa.Pendiente)).Estado);
        Assert.Equal((1, 17d), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno)));
        Assert.Empty(await AvisosAsync(t));
    }

    [FactConFirebird]
    public async Task Si_eleventa_y_el_pos_venden_entre_recibir_y_mandar_la_recepcion_entra_igual()
    {
        await using var t = await TiendaAsync();
        // Eleventa vendió una pluma que no tenía (quedó en −1) y la lectura lo trajo.
        await t.E.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = -1 WHERE PRODUCTO_ID = 10");
        await LeerEleventaAsync(t.Http);
        var caja = await AbrirAsync(t.Servicio, t.De(Pluma));

        // Llegan 3 y el POS vende 1 enseguida: la venta espera a la recepción (va primero), y la recepción entra aunque eleventa estuviera en −1.
        await Leer<AgregadoDto>(await AgregarAsync(t, Pluma, 3, 400));
        var envio = await UltimaRecepcionAsync(t);
        await CobrarAsync(caja);
        await PilotoDePrueba.MandarAsync(caja);

        await using var db = t.Servicio.Base();
        Assert.Equal(EstadoEnvioEleventa.Enviada, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio)).Estado);
        Assert.Equal((1, 1d), (await RecibosAsync(t), await EnEleventaAsync(t, Pluma)));
        Assert.Equal(-1d, Convert.ToDouble(await t.E.ValorAsync("SELECT CANTIDAD_ANTERIOR FROM INVENTARIO_HISTORIAL WHERE RECIBO_INVENTARIO_ID = 831")));
        await LeerEleventaAsync(t.Http);
        Assert.Equal(1m, await HayAsync(t, Pluma));
    }

    [FactConFirebird]
    public async Task Un_intento_que_entro_sin_saberse_se_encuentra_por_su_marca_aunque_el_interruptor_se_haya_apagado()
    {
        await using var t = await TiendaAsync();
        await ApagarAsync(t);
        // Una recepción en la bandeja (como la pone el POS, sin pedir la vuelta) que un intento escribió en eleventa sin que aquí se supiera: sigue
        // pendiente, con un intento.
        Guid envio;
        await using (var db = t.Servicio.Base())
        {
            var compra = new PapeleriaPos.Nucleo.Inventario.Compra
            {
                SucursalId = t.Caja.SucursalId, ProveedorId = (await db.Proveedores.FirstAsync()).Id, Folio = 901, RecibioId = t.Dueno.UsuarioId,
                AbiertaUtc = DateTime.UtcNow,
            };
            db.Compras.Add(compra);
            var cuaderno = await db.Variantes.SingleAsync(v => v.Id == t.De(Cuaderno));
            envio = (await RecibirConEleventa.EncolarAsync(db, compra.Id, null, [new(cuaderno, Cantidad.Piezas(5), 10000)], DateTime.UtcNow))!.Id;
            await db.SaveChangesAsync();
            var pendiente = await db.EnviosAEleventa.SingleAsync(e => e.Id == envio);
            var armada = await RecepcionesParaEleventa.ArmarAsync(db, pendiente);
            await EnvioEleventa.RecibirAsync(t.E.Servidor, new CajaEnEleventa(1, 7, "10.0.0.10"), armada.Recepcion!);
            (pendiente.Estado, pendiente.Error, pendiente.Intentos) = (EstadoEnvioEleventa.Pendiente, null, 1);
            await db.SaveChangesAsync();
        }

        // Apagado, no se escribe; pero antes de esperar se busca por su marca, y ya estaba: queda como enviada, con su recibo y sin duplicarse.
        var mandada = await MandarAsync(t, envio);
        Assert.Equal((EstadoEnvioEleventa.Enviada, 831), (mandada.Estado, mandada.IdEleventa));
        Assert.Equal((1, 17d), (await RecibosAsync(t), await EnEleventaAsync(t, Cuaderno)));
        await using var otra = t.Servicio.Base();
        Assert.Equal(831, (await otra.RecepcionesEnEleventa.AsNoTracking().SingleAsync(r => r.EnvioId == envio)).ReciboEleventa);
    }

    [FactConFirebird]
    public async Task Ya_la_capture_en_eleventa_deja_de_mandarla_y_la_existencia_sigue_a_eleventa()
    {
        await using var t = await TiendaAsync();
        await t.E.EjecutarAsync("UPDATE PRODUCTOS SET ES_KIT = 't' WHERE ID = 11");
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        var envio = await UltimaRecepcionAsync(t);
        Assert.Equal(EstadoEnvioEleventa.PorRevisar, (await MandarAsync(t, envio)).Estado);
        // Alguien la capturó en el F4 de eleventa.
        await t.E.EjecutarAsync("UPDATE INVENTARIO_BALANCES SET CANTIDAD_ACTUAL = 17 WHERE PRODUCTO_ID = 11");

        await Leer<EstadoEnviosEleventaDto>(await t.Http.PostAsJsonAsync($"api/eleventa/envios/{envio}/a-mano", new SolicitudAnotadoAMano(t.Dueno.UsuarioId, null)));

        await using (var db = t.Servicio.Base())
            Assert.Equal(EstadoEnvioEleventa.AMano, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio)).Estado);
        Assert.Empty(await AvisosAsync(t));
        await LeerEleventaAsync(t.Http);
        Assert.Equal((17m, 0), (await HayAsync(t, Cuaderno), await RecibosAsync(t)));
    }

    [FactConFirebird]
    public async Task Con_costo_cero_en_la_nota_se_promedia_con_cero_como_F4()
    {
        await using var t = await TiendaAsync();

        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 0));
        Assert.Equal(EstadoEnvioEleventa.Enviada, (await MandarAsync(t, await UltimaRecepcionAsync(t))).Estado);

        // Un regalo: el detalle a $0 y el costo nuevo (12 × 18.50 + 5 × 0) / 17.
        Assert.Equal(0f, Convert.ToSingle(await t.E.ValorAsync("SELECT COSTO_UNITARIO FROM INVENTARIO_RECIBOS_DETALLE WHERE INVENTARIO_RECIBO_ID = 831")));
        Assert.Equal(13.0588f, Convert.ToSingle(await t.E.ValorAsync("SELECT PCOSTO FROM PRODUCTOS WHERE ID = 11")));
        Assert.Equal(17d, await EnEleventaAsync(t, Cuaderno));
    }

    [FactConFirebird]
    public async Task Una_recepcion_que_eleventa_rechaza_una_y_otra_vez_queda_por_revisar_y_no_detiene_las_ventas()
    {
        await using var t = await TiendaAsync();
        // Eleventa rechaza cada recibo (una columna obligatoria que el POS no conoce): no es la red ni un choque de candados.
        await t.E.EjecutarAsync("ALTER TABLE INVENTARIO_RECIBOS_DETALLE ADD OBLIGATORIA INTEGER NOT NULL");
        var caja = await AbrirAsync(t.Servicio, t.De(Pluma));
        await Leer<AgregadoDto>(await AgregarAsync(t, Cuaderno, 5, 2000));
        var envio = await UltimaRecepcionAsync(t);

        // Una vuelta tras otra hasta los cinco rechazos (revisión de #305): por revisar, con su aviso, en lugar de reintentarse para siempre.
        EnvioAEleventa ultima = null!;
        for (var vuelta = 0; vuelta < PapeleriaPos.Servicio.EnvioVentasEleventa.RechazosDelCatalogo + 2 && ultima?.Estado != EstadoEnvioEleventa.PorRevisar; vuelta++)
        {
            var antes = ultima?.Intentos ?? 0;
            Assert.Equal(HttpStatusCode.Accepted, (await t.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            ultima = await EsperarElIntentoCompletoAsync(t.Servicio, async () =>
            {
                await using var db = t.Servicio.Base();
                return await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio);
            }, e => e.Intentos > antes || e.Estado != EstadoEnvioEleventa.Pendiente);
        }
        Assert.Equal((EstadoEnvioEleventa.PorRevisar, PapeleriaPos.Servicio.EnvioVentasEleventa.RechazosDelCatalogo), (ultima.Estado, ultima.Rechazos));
        Assert.Single(await AvisosAsync(t));
        Assert.Equal(17m, await HayAsync(t, Cuaderno));

        // Una venta de la caja (de otro producto) entra igual: el rechazo de la recepción no la atora ni es «el último error» de las ventas.
        await CobrarAsync(caja);
        var envios = await PilotoDePrueba.MandarAsync(caja);
        Assert.Null(envios.UltimoError);
        Assert.Contains(envios.PorAtender, e => e.Id == envio && e.Estado == EstadoEnvioEleventa.PorRevisar);
        Assert.Equal(49d, await EnEleventaAsync(t, Pluma));
    }
}
