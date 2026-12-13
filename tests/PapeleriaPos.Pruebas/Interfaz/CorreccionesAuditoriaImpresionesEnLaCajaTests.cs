using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresion;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Pruebas de extremo a extremo en la caja (sin navegador, operadas con teclado y contra el servicio real) para A8-04, A8-05 y A8-06.
/// </summary>
public sealed class CorreccionesAuditoriaImpresionesEnLaCajaTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static ServiceProvider Servicios(ConexionCaja conexion, HttpClient http, IColasDeEstaPc? colas = null)
    {
        var sc = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(http, conexion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba());
        if (colas is not null)
            sc.AddSingleton(colas);
        return sc.BuildServiceProvider();
    }

    private static async Task<T> HastaQue<T>(Func<Task<T>> leer, Func<T, bool> condicion)
    {
        var limite = DateTime.UtcNow.AddSeconds(20);
        T valor;
        while (!condicion(valor = await leer()) && DateTime.UtcNow < limite)
            await Task.Delay(50);
        return valor;
    }

    private sealed class ColasExtraDePrueba(IReadOnlyList<ColaDeWindows> colas, ResultadoConservar alConservar) : IColasDeEstaPc
    {
        public List<ColaDeWindows> Lista { get; } = [.. colas];
        public ColasDeEstaCaja Vigiladas { get; } = new([]);
        public List<(string Cola, bool Conservar)> Pedidos { get; } = [];

        public bool EsPrueba => false;
        public bool QuitarImpresos => true;
        public IReadOnlyList<ColaDeWindows> Leer() => [.. Lista];
        public string? DelAgente(string cola) => Vigiladas.Colas.Any(c => c.Cola == cola) ? $"Vigilando «{cola}»" : null;
        public Task<(int Borrados, int Quedaron)> BorrarImpresosAsync(string cola) => Task.FromResult((0, 0));

        public Task<ResultadoConservar> ConservarAsync(string cola, bool conservar)
        {
            Pedidos.Add((cola, conservar));
            if (alConservar == ResultadoConservar.Quedo)
            {
                var i = Lista.FindIndex(c => c.Nombre == cola);
                if (i >= 0)
                    Lista[i] = Lista[i] with { Conserva = conservar };
            }
            return Task.FromResult(alConservar);
        }

        public Task<ResultadoConservar> ConservarComoAdministradorAsync(string cola, bool conservar, CancellationToken ct) =>
            Task.FromResult(ResultadoConservar.Cancelado);

        public Task<IReadOnlyList<string>> GuardarAsync(IReadOnlyList<ColaVigilada> elegidas)
        {
            Vigiladas.Poner(elegidas);
            return Task.FromResult<IReadOnlyList<string>>([]);
        }
    }

    [Fact]
    public async Task A8_04_En_Configuracion_se_ve_ventana_y_limpiezas_y_se_reinicia_calibracion_con_teclado()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (http, caja, cajero, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await ApiDeImpresoras.Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("wf-cal-ventana", 10, 5))));

        var ahora = DateTime.UtcNow;
        var hace75 = ahora.AddDays(-75);
        var hace5 = ahora.AddDays(-5);
        var viejoTrabajo = ApiDeImpresoras.Trabajo(caja, "Viejo.pdf", 5, hace75.AddHours(1), 1);
        var recienteTrabajo = ApiDeImpresoras.Trabajo(caja, "Reciente.pdf", 5, hace5.AddHours(1), 1);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", viejoTrabajo));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", recienteTrabajo));
        await using (var db = servicio.Base())
        {
            var imp = await db.Set<Impresora>().SingleAsync(i => i.SucursalId == caja.SucursalId && i.Numero == 1);
            var v = await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == viejoTrabajo.Id);
            v.TintaK = 467.5 * 5;
            var r = await db.Set<TrabajoImpresion>().SingleAsync(t => t.Id == recienteTrabajo.Id);
            r.TintaK = 467.5 * 5;
            // Lecturas viejas (hace 75 días): deben quedar fuera de la ventana de 60 días.
            db.Set<LecturaImpresora>().AddRange(
                new LecturaImpresora { SucursalId = caja.SucursalId, ImpresoraId = imp.Id, TomadaUtc = hace75, TintaK = 90, TintaC = 90, TintaM = 90, TintaY = 90, Mantenimiento = 80, Contador = 100, ContadorBN = 100, ContadorColor = 0 },
                new LecturaImpresora { SucursalId = caja.SucursalId, ImpresoraId = imp.Id, TomadaUtc = hace75.AddHours(2), TintaK = 20, TintaC = 90, TintaM = 90, TintaY = 90, Mantenimiento = 80, Contador = 105, ContadorBN = 105, ContadorColor = 0 });
            // Lecturas recientes (hace 5 días): limpieza sin páginas (-6 pts) + impresión (-10 pts por 5 estimados).
            db.Set<LecturaImpresora>().AddRange(
                new LecturaImpresora { SucursalId = caja.SucursalId, ImpresoraId = imp.Id, TomadaUtc = hace5, TintaK = 80, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 200, ContadorBN = 200, ContadorColor = 0 },
                new LecturaImpresora { SucursalId = caja.SucursalId, ImpresoraId = imp.Id, TomadaUtc = hace5.AddMinutes(30), TintaK = 74, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 200, ContadorBN = 200, ContadorColor = 0 },
                new LecturaImpresora { SucursalId = caja.SucursalId, ImpresoraId = imp.Id, TomadaUtc = hace5.AddHours(2), TintaK = 64, TintaC = 80, TintaM = 80, TintaY = 80, Mantenimiento = 80, Contador = 205, ContadorBN = 205, ContadorColor = 0 });
            await db.SaveChangesAsync();
        }

        // Quien no configura la impresora no puede reiniciar la medición.
        var sinPermiso = await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresoras/1/calibracion/reiniciar",
            new SolicitudCalibracion(cajero.UsuarioId));
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);

        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = Servicios(conexion, servicio.Fabrica.CreateClient());
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var sesion = await cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = sesion });

        await p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains("Ventana: últimos 60 días"), "ventana de calibración");
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("6 pts en limpiezas aparte", texto);

        // Aplicamos la corrección actual primero (sube de × 1.000).
        await p.OprimirAsync(await p.BotonAsync("Aplicar la corrección"));
        await p.OprimirAsync(await p.BotonAsync("Aplicar"));
        await p.EsperarAsync(t => t.Contains("Corrección aplicada"), "corrección aplicada");
        var aplicada = await cliente.CalibracionAsync(caja.SucursalId, 1);
        var actualAplicado = aplicada.Canales.Single(c => c.Canal == "Negro").Actual;
        Assert.True(actualAplicado > 1.2);

        // Reiniciar medición con teclado: cancelar primero con «No», luego confirmar con Enter.
        await p.OprimirAsync(await p.EsperarElementoAsync("cal-reiniciar-1"));
        await p.OprimirAsync(await p.EsperarElementoAsync("cal-reiniciar-no-1"));
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, e => e.Id == "cal-reiniciar-confirmar-1");

        await p.OprimirAsync(await p.PorIdAsync("cal-reiniciar-1"));
        await p.OprimirAsync(await p.EsperarElementoAsync("cal-reiniciar-confirmar-1"));
        await p.EsperarAsync(t => t.Contains("Medición reiniciada"), "medición reiniciada");
        await p.EsperarAsync(t => PantallaSinNavegador.Limpio(t).Contains("reiniciada el "), "fecha de reinicio");

        var cal = await cliente.CalibracionAsync(caja.SucursalId, 1);
        Assert.NotNull(cal.ReiniciadaLocal);
        Assert.Equal(0, cal.CarasImpresora);
        Assert.Equal(actualAplicado, cal.Canales.Single(c => c.Canal == "Negro").Actual, 3);
        await using (var db = servicio.Base())
            Assert.Contains(await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync(),
                d => d.Contains("Reinició la medición de calibración de «WF-6590»"));
    }

    [Fact]
    public async Task A8_05_Papel_ligado_en_Configuracion_sigue_al_inventario_al_cambiar_costo()
    {
        await using var propio = await ServicioDePrueba.CrearAsync();
        var http = propio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = Servicios(conexion, http);
        var cliente = servicios.GetRequiredService<ClienteCaja>();
        var dueno = await cliente.EntrarAsync("dueno", "3333");

        // Creamos una hoja en el departamento de papel con costo promedio de 40 centavos ($0.40/hoja) en inventario.
        var papeles = await cliente.PapelesDelInventarioAsync();
        var dePapel = (await cliente.OpcionesCatalogoAsync()).Departamentos.First(d => papeles.Departamentos.Contains(d.Nombre));
        await cliente.GuardarProductoAsync(new SolicitudGuardarProducto(dueno.UsuarioId, caja.SucursalId,
            new FichaProductoDto(null, "Hoja sigue inventario", dePapel.Id, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [new VarianteFichaDto(null, "", UnidadBase.Pieza, true, [new PresentacionFichaDto(null, "Hoja", 1000, true, [])],
                    [new PrecioFichaDto(null, 1000, 200)])])));
        var varianteId = (await cliente.PapelesDelInventarioAsync()).Variantes.Single(v => v.Nombre == "Hoja sigue inventario").Id;
        await using (var db = propio.Base())
        {
            db.Existencias.Add(new Existencia { SucursalId = caja.SucursalId, VarianteId = varianteId, Cantidad = Cantidad.Piezas(100), CostoCentavos = 4000 });
            await db.SaveChangesAsync();
        }

        await using (var p = new PantallaSinNavegador(servicios))
        {
            await p.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = dueno });
            var carta = (await cliente.CostosImpresionAsync(caja.SucursalId, dueno.UsuarioId))!.Costos.Papeles.ToList()
                .FindIndex(x => x.Tamano == "Carta" && x.Grupo == "Normal");
            await p.EsperarElementoAsync($"costo-papel-producto-{carta}");
            await p.DispararAsync(await p.PorIdAsync($"costo-papel-producto-{carta}"), "onchange", new ChangeEventArgs { Value = varianteId.ToString() });
            await p.EsperarAsync(t => t.Contains("Del inventario"), "marca de seguimiento al inventario");

            var inputPrecio = await p.PorIdAsync($"costo-papel-{carta}");
            Assert.True(inputPrecio.Atributos.ContainsKey("disabled"));
            Assert.Equal("200.00", inputPrecio.Valor); // 500 hojas * $0.40 = $200.00
        }

        // Cambia el costo promedio en el inventario a 65 centavos ($0.65/hoja = $325.00 el paquete de 500).
        await using (var db = propio.Base())
        {
            var ex = await db.Existencias.SingleAsync(e => e.SucursalId == caja.SucursalId && e.VarianteId == varianteId);
            ex.CostoCentavos = 6500;
            await db.SaveChangesAsync();
        }

        await using (var p2 = new PantallaSinNavegador(servicios))
        {
            await p2.AbrirAsync<ConfiguracionImpresora>(new() { [nameof(ConfiguracionImpresora.Caja)] = caja, [nameof(ConfiguracionImpresora.Sesion)] = dueno });
            var carta = (await cliente.CostosImpresionAsync(caja.SucursalId, dueno.UsuarioId))!.Costos.Papeles.ToList()
                .FindIndex(x => x.Tamano == "Carta" && x.Grupo == "Normal");
            await p2.EsperarElementoAsync($"costo-papel-inventario-{carta}");
            var inputActualizado = await p2.PorIdAsync($"costo-papel-{carta}");
            Assert.True(inputActualizado.Atributos.ContainsKey("disabled"));
            Assert.Equal("325.00", inputActualizado.Valor);
        }
    }

    [Fact]
    public async Task A8_06_PorCobrar_y_SoloLoQueSalio_en_API_usan_costos_de_la_impresora_del_trabajo()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (http, caja, _, dueno) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await ApiDeImpresoras.Leer<EstadoImpresoraDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresora",
            new SolicitudConfiguracionImpresora(dueno.UsuarioId, new ConfiguracionImpresoraDto("wf-1", 10, 5))));
        var l5590 = await ApiDeImpresoras.Leer<ImpresoraDto>(await http.PostAsJsonAsync(ApiDeImpresoras.Ruta(caja),
            new SolicitudNuevaImpresora(dueno.UsuarioId, "L5590 Propia", PerfilImpresora.L5590, null)));

        var estado = (await http.GetFromJsonAsync<EstadoCostosImpresionDto>($"api/sucursales/{caja.SucursalId}/impresiones/costos?usuarioId={dueno.UsuarioId}"))!;
        var costosSucursal = estado.Costos with { Margen = MargenDeImpresiones.Unico, MargenUnico = 20m, MargenPapel = 20m, CobroMinimo = 0m, RedondeoA = 0m };
        await ApiDeImpresoras.Leer<EstadoCostosImpresionDto>(await http.PutAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/costos",
            new SolicitudCostosImpresion(dueno.UsuarioId, costosSucursal)));

        await ApiDeImpresoras.Leer<EstadoCostosImpresionDto>(await http.PutAsJsonAsync(
            $"api/sucursales/{caja.SucursalId}/impresoras/{l5590.Numero}/consumibles",
            new SolicitudConsumiblesImpresora(dueno.UsuarioId,
                [new("Negro", 100m, 4300), new("Cian", 100m, 7300), new("Magenta", 100m, 7300), new("Amarillo", 100m, 7300)], 150m, 40_000)));
        await ApiDeImpresoras.Leer<EstadoCostosImpresionDto>(await http.PutAsJsonAsync(
            $"api/sucursales/{caja.SucursalId}/impresoras/{l5590.Numero}/margenes",
            new SolicitudMargenesImpresora(dueno.UsuarioId,
                new MargenesImpresionDto(MargenDeImpresiones.Unico, 300m, costosSucursal.TramosPorTrabajo, costosSucursal.TramosPorHoja,
                    MargenPapel: 400m, costosSucursal.Curvas!))));

        var trabajo = ApiDeImpresoras.Trabajo(caja, "FotoL5590.pdf", 10, DateTime.UtcNow, l5590.Numero);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", trabajo));
        await using (var db = servicio.Base())
        {
            var t = await db.Set<TrabajoImpresion>().SingleAsync(x => x.Id == trabajo.Id);
            t.CarasContadas = 4;
            t.CostoTintaCentavos = 120;
            t.CostoPapelCentavos = 80;
            t.CostoOtrosCentavos = 0;
            t.CostoCentavos = 200;
            t.PrecioCentavos = 2500;
            await db.SaveChangesAsync();
        }

        var porCobrar = (await http.GetFromJsonAsync<List<ImpresionPorCobrarDto>>(
            $"api/sucursales/{caja.SucursalId}/impresiones/por-cobrar?usuarioId={dueno.UsuarioId}"))!.Single(x => x.Id == trabajo.Id);
        // Con margen propio de 300 % (tinta 120 -> 480) y margen de papel propio de 400 % (papel 80 -> 400) = 880 cts (con papel de sucursal 20 % sería 576 cts).
        Assert.Equal(880, porCobrar.PrecioSoloLoQueSalioCentavos);

        var cobradoParcial = await ApiDeImpresoras.Leer<ImpresionPorCobrarDto>(await http.PostAsJsonAsync(
            $"api/impresiones/{trabajo.Id}/solo-lo-que-salio", new SolicitudSoloLoQueSalio(dueno.UsuarioId)));
        Assert.Equal(880, cobradoParcial.PrecioCentavos);
    }

    [Theory]
    [InlineData(ResultadoConservar.Quedo)]
    [InlineData(ResultadoConservar.Denegado)]
    public async Task A8_06_ColasDeEstaPc_activa_conservar_en_cola_extra_al_vigilarla_y_avisa_si_Windows_niega(ResultadoConservar resultadoWindows)
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var sesion = (await (await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333"))).Content.ReadFromJsonAsync<SesionDto>())!;

        var colaExtra = new ColaDeWindows("Impresora Extra", "EPSON L5590 Series", "IP_extra", PuertoDeLaCola.TcpIp, "10.9.9.9", false, true, 0, 0);
        var colas = new ColasExtraDePrueba([colaExtra], resultadoWindows);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = Servicios(conexion, http, colas);
        await using var p = new PantallaSinNavegador(servicios);

        await p.AbrirAsync<ColasDeEstaPc>(new()
        {
            [nameof(ColasDeEstaPc.Caja)] = caja,
            [nameof(ColasDeEstaPc.Sesion)] = sesion,
            [nameof(ColasDeEstaPc.Impresoras)] = new List<ImpresoraDto>
            {
                new(1, "L5590", PerfilImpresora.L5590, true, new EstadoImpresoraDto(new ConfiguracionImpresoraDto(null, 15, 5), null, null, null), true),
            },
            [nameof(ColasDeEstaPc.ConControlPrint)] = false,
        });

        await p.DispararAsync(await p.EsperarElementoAsync("cola-0-numero"), "onchange", new ChangeEventArgs { Value = "1" });
        await p.OprimirAsync(await p.PorIdAsync("colas-guardar"));

        var pedido = Assert.Single(colas.Pedidos);
        Assert.Equal(("Impresora Extra", true), pedido);
        var resultado = PantallaSinNavegador.Limpio((await p.PorIdAsync("colas-resultado")).Texto);
        if (resultadoWindows == ResultadoConservar.Quedo)
        {
            Assert.DoesNotContain("No se pudo activar", resultado);
            Assert.True(colas.Lista.Single().Conserva);
            await using var db = servicio.Base();
            Assert.Contains(await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync(),
                d => d.Contains("«Conservar documentos impresos»") && d.Contains("Impresora Extra") && d.Contains("se activó"));
        }
        else
        {
            Assert.Contains("No se pudo activar «Conservar documentos impresos» en «Impresora Extra»", resultado);
            Assert.Contains("detalle (→)", resultado);
        }
    }
}
