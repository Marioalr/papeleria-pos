using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using PapeleriaPos.Pruebas.Interfaz;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Cierre de una compra a ciegas idempotente y protegido con el candado de escritura desde antes de leer la compra (auditoría 2, A13-50):
/// dos cierres a la vez (dos contextos o dos intentos en pantalla) dejan un solo movimiento en el kardex, un solo renglón en la bitácora
/// y, en el piloto con el interruptor prendido, una sola recepción en eleventa. El permiso se revisa antes de regresar una compra ya
/// cerrada (C1). Los datos son inventados.
/// </summary>
public sealed class CierreDeCompraIdempotenteTests
{
    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private sealed class LlamadasAlCerrar : DelegatingHandler
    {
        private readonly TaskCompletionSource _suelta = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _cuantas;

        public bool Detener { get; set; }
        public int Cuantas => Volatile.Read(ref _cuantas);
        public void Soltar() => _suelta.TrySetResult();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
        {
            if (solicitud.RequestUri!.AbsolutePath.EndsWith("/cerrar", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _cuantas);
                if (Detener)
                    await _suelta.Task.WaitAsync(ct);
            }
            return await base.SendAsync(solicitud, ct);
        }
    }

    private static async Task<(Guid CompraId, Guid SucursalId, Guid VarianteId, Guid EncargadoId, Guid CajeroId)> CompraPorCerrarAsync(
        ServicioDePrueba servicio, string nombreProducto)
    {
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var departamento = (await http.GetFromJsonAsync<OpcionesCatalogoDto>("api/catalogo/opciones"))!.Departamentos[0].Id;
        var proveedor = await Leer<ProveedorDto>(await http.PostAsJsonAsync("api/proveedores", new SolicitudGuardarProveedor(encargado.UsuarioId,
            caja.SucursalId, new ProveedorDto(null, $"Proveedor {Guid.NewGuid():N}"[..20], null, null, null))));
        var codigo = $"CI{Guid.NewGuid():N}"[..14];
        var ficha = await Leer<FichaProductoDto>(await http.PostAsJsonAsync("api/catalogo/productos", new SolicitudGuardarProducto(encargado.UsuarioId,
            caja.SucursalId, new FichaProductoDto(null, nombreProducto, departamento, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true,
                    [new PresentacionFichaDto(null, "Pieza", 1000, true, [new CodigoFichaDto(codigo)])],
                    [new PrecioFichaDto(null, 1000, 2000)])]))));
        var variante = ficha.Variantes[0].Id!.Value;
        var pieza = ficha.Variantes[0].Presentaciones.Single(p => p.EsBase).Id!.Value;
        var compra = await Leer<CompraDto>(await http.PostAsJsonAsync("api/compras",
            new SolicitudAbrirCompra(encargado.UsuarioId, caja.SucursalId, proveedor.Id!.Value, "N-50")));
        await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/conteo", new SolicitudConteo(encargado.UsuarioId, variante, pieza, 6000)));
        await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/terminar-conteo", new SolicitudCompra(encargado.UsuarioId)));
        await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/renglones",
            new SolicitudRenglonCompra(encargado.UsuarioId, null, variante, pieza, 6000, 6000, "PRV-50")));
        return (compra.Id, caja.SucursalId, variante, encargado.UsuarioId, cajero.UsuarioId);
    }

    [Fact]
    public async Task Dos_cierres_a_la_vez_de_la_misma_compra_dejan_un_solo_kardex_y_un_solo_renglon_en_bitacora()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        for (var corrida = 0; corrida < 5; corrida++)
        {
            var (compraId, sucursalId, varianteId, encargadoId, _) = await CompraPorCerrarAsync(servicio, $"Cuaderno paralelo {corrida}");

            using var listo = new Barrier(2);
            Task<CompraDto> CerrarEnOtroContextoAsync() => Task.Run(async () =>
            {
                await using var db = servicio.Base();
                var registro = new RegistroCompras(db);
                listo.SignalAndWait();
                return await registro.CerrarAsync(compraId, encargadoId);
            });

            var resultados = await Task.WhenAll(CerrarEnOtroContextoAsync(), CerrarEnOtroContextoAsync());

            Assert.All(resultados, r => Assert.Equal((EstadoCompra.Cerrada, compraId), (r.Estado, r.Id)));
            await using var verificacion = servicio.Base();
            var existencia = await verificacion.Existencias.AsNoTracking().SingleAsync(x => x.SucursalId == sucursalId && x.VarianteId == varianteId);
            Assert.Equal((6m, 6000L), (existencia.Cantidad.EnUnidades, existencia.CostoCentavos));
            Assert.Single(await verificacion.MovimientosInventario.AsNoTracking()
                .Where(m => m.DocumentoTipo == nameof(Compra) && m.DocumentoId == compraId).ToListAsync());
            var folio = resultados[0].Folio;
            Assert.Single(await verificacion.Bitacora.AsNoTracking()
                .Where(b => b.Accion == AccionControlada.CostearCompra && b.Detalle.StartsWith($"Cerró la compra {folio} "))
                .ToListAsync());
        }
    }

    [Fact]
    public async Task Quien_no_puede_cerrar_compras_no_recibe_una_compra_ya_cerrada()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (compraId, _, _, encargadoId, cajeroId) = await CompraPorCerrarAsync(servicio, "Goma permiso cierre");
        var http = servicio.Fabrica.CreateClient();

        await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compraId}/cerrar", new SolicitudCompra(encargadoId)));
        var porCajero = await http.PostAsJsonAsync($"api/compras/{compraId}/cerrar", new SolicitudCompra(cajeroId));

        Assert.Equal(HttpStatusCode.Forbidden, porCajero.StatusCode);
    }

    [FactConFirebird]
    public async Task En_el_piloto_con_interruptor_prendido_dos_cierres_a_la_vez_mandan_una_sola_recepcion_a_eleventa_y_apagado_despues_no_falla()
    {
        var (e, _) = await EleventaAsync();
        try
        {
            await e.ProductoAsync(11, "CUAD-CIERRE", "Cuaderno cierre paralelo", depto: 5, costo: 10, precio: 20, existencia: 4);
            await e.EjecutarAsync("CREATE TABLE CONFIGURACION (ID TLLAVE NOT NULL, PARAMETRO TCADENALARGA, CAJA_ID TLLAVE, VALOR BLOB SUB_TYPE 0 SEGMENT SIZE 80, PRIMARY KEY (ID))");
            await e.EjecutarAsync("INSERT INTO CONFIGURACION (ID, PARAMETRO, CAJA_ID, VALOR) VALUES (31, 'inventarios.metodo_costo', -1, @v)",
                ("v", System.Text.Encoding.Latin1.GetBytes(EnvioEleventa.CostoPromedio)));
            await e.EjecutarAsync("SET GENERATOR GEN_INVENTARIO_RECIBOS_ID TO 830");

            var ajustes = Ajustes(e.Servidor, leer: true).Append(("Eleventa:CatalogoDesdeElPos", "true")).ToArray();
            await using var servicio = await ServicioDePrueba.CrearAsync(ajustes);
            await MapearAsync(servicio);
            var http = servicio.Fabrica.CreateClient();
            var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
            var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
            await EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoEleventaDto>("api/eleventa"))!, x => x.Lecturas >= 1 && x.Bien);
            Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/interruptor/prender",
                new SolicitudPrenderInterruptor(dueno.UsuarioId, PantallaDelInterruptor.RecibirMercancia))).IsSuccessStatusCode);

            Guid cuaderno;
            await using (var db = servicio.Base())
                cuaderno = (await db.MapeosImportacion.AsNoTracking()
                    .SingleAsync(m => m.Origen == SincronizacionEleventa.Origen && m.Entidad == nameof(Variante) && m.IdOrigen == "11")).IdNuevo;
            Guid pieza;
            await using (var db = servicio.Base())
                pieza = (await db.Presentaciones.AsNoTracking().SingleAsync(p => p.VarianteId == cuaderno && p.EsBase)).Id;
            var proveedor = await Leer<ProveedorDto>(await http.PostAsJsonAsync("api/proveedores",
                new SolicitudGuardarProveedor(dueno.UsuarioId, caja.SucursalId, new ProveedorDto(null, "Papelera piloto", null, null, null))));
            var compra = await Leer<CompraDto>(await http.PostAsJsonAsync("api/compras",
                new SolicitudAbrirCompra(dueno.UsuarioId, caja.SucursalId, proveedor.Id!.Value, "N-88")));
            await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/conteo", new SolicitudConteo(dueno.UsuarioId, cuaderno, pieza, 5000)));
            await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/terminar-conteo", new SolicitudCompra(dueno.UsuarioId)));
            await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/renglones",
                new SolicitudRenglonCompra(dueno.UsuarioId, null, cuaderno, pieza, 5000, 6000, null)));

            using var listo = new Barrier(2);
            Task<CompraDto> CerrarAsync() => Task.Run(async () =>
            {
                await using var db = servicio.BaseConInterruptor();
                var registro = new RegistroCompras(db, lecturaDeEleventa: true, aEleventa: true);
                listo.SignalAndWait();
                return await registro.CerrarAsync(compra.Id, dueno.UsuarioId);
            });

            var cierres = await Task.WhenAll(CerrarAsync(), CerrarAsync());
            Assert.All(cierres, c => Assert.Equal(EstadoCompra.Cerrada, c.Estado));

            Guid envioId;
            await using (var db = servicio.Base())
                envioId = (await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Tipo == TipoEnvioEleventa.Recepcion && x.CompraId == compra.Id)).Id;

            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            var mandado = await EsperarAsync(async () =>
            {
                await using var db = servicio.Base();
                return await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Id == envioId);
            }, x => x.Estado != EstadoEnvioEleventa.Pendiente || x.Error is not null);

            Assert.Equal(EstadoEnvioEleventa.Enviada, mandado.Estado);
            Assert.Equal(1, Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM INVENTARIO_RECIBOS")));
            Assert.Equal(9d, Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 11")));

            // Ya apagado el interruptor, un segundo intento sobre la compra ya cerrada regresa la compra sin pedir prenderlo.
            Assert.True((await http.PostAsJsonAsync($"api/cajas/{caja.Id}/interruptor/apagar",
                new SolicitudApagarInterruptor(dueno.UsuarioId, AunqueSeUse: true))).IsSuccessStatusCode);
            var repetido = await Leer<CompraDto>(await http.PostAsJsonAsync($"api/compras/{compra.Id}/cerrar", new SolicitudCompra(dueno.UsuarioId)));
            Assert.Equal(EstadoCompra.Cerrada, repetido.Estado);
        }
        finally
        {
            await e.DisposeAsync();
        }
    }

    [Fact]
    public async Task En_pantalla_un_segundo_clic_en_si_cerrar_mientras_guarda_no_manda_otra_peticion()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (compraId, _, _, _, _) = await CompraPorCerrarAsync(servicio, "Regla de cierre en pantalla");
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var encargado = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("encargado", "2222")));
        var llamadas = new LlamadasAlCerrar { Detener = true };
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var cliente = new ClienteCaja(servicio.Fabrica.CreateDefaultClient(new Uri("http://localhost/"), llamadas), conexion);
        var pagina = new PaginaQueContesta();
        await using var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();

        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<CompraAbierta>(new()
        {
            [nameof(CompraAbierta.Caja)] = caja,
            [nameof(CompraAbierta.Sesion)] = encargado,
            [nameof(CompraAbierta.CompraId)] = compraId,
        });
        await p.EsperarAsync(t => t.Contains("Cerrar la compra"), "el botón de cerrar");
        await p.OprimirAsync(await p.BotonAsync("Cerrar la compra"));
        await p.EsperarElementoAsync("cerrar-si");
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == "#cerrar-si");

        var primero = p.OprimirAsync(await p.PorIdAsync("cerrar-si"));
        await p.EsperarAsync(_ => llamadas.Cuantas > 0, "la primera petición de cierre");
        await p.DispararAsync(await p.PorIdAsync("cerrar-si"), "onclick", new MouseEventArgs());
        llamadas.Soltar();
        await primero;

        await p.EsperarAsync(t => t.Contains("La compra entró al inventario."), "la confirmación de cierre");
        Assert.Equal(1, llamadas.Cuantas);
        Assert.Empty(p.Errores);
    }
}
