using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Impresiones.Medicion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Cotizar con el papel de la lista y con el cuadro del driver (el dueño, 2026-11-29; docs/propuestas/cotizar-con-el-driver.md): el papel se elige
/// de los de la Configuración, como en F2; «Opciones del driver…» abre las Preferencias de impresión (aquí, un driver falso) y lo elegido ahí se
/// cotiza. Sin el cuadro (la caja del navegador), no sale el botón.
/// </summary>
public sealed class CotizarConElDriverTests(ServicioConVariasImpresoras servicio) : IClassFixture<ServicioConVariasImpresoras>
{
    private sealed class MedidorFalso : IMedidorPdf
    {
        public Task<DocumentoMedido> MedirAsync(Stream pdf, IProgress<AvanceMedicion>? avance = null, CancellationToken ct = default) =>
            Task.FromResult(new DocumentoMedido([new PageCoverage(0, 0, 0, 0.05, 0.05, 88.4, false), new PageCoverage(0, 0, 0, 0.05, 0.05, 88.4, false)],
                null, null));
    }

    private sealed class DriverFalso(JobSettings? elige) : IOpcionesDelDriver
    {
        public JobSettings? ConQueAbrio { get; private set; }

        public bool Hay(int? impresora) => true;

        public Task<LoDelDriver?> ElegirAsync(int? impresora, JobSettings actuales)
        {
            ConQueAbrio = actuales;
            return Task.FromResult(elige is null ? null : new LoDelDriver(elige, [], "WF-6590 de prueba"));
        }
    }

    private sealed class ArchivoFalso : IBrowserFile
    {
        public string Name => "Tarea.pdf";
        public DateTimeOffset LastModified => DateTimeOffset.UtcNow;
        public long Size => 4;
        public string ContentType => "application/pdf";

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream("%PDF"u8.ToArray());
    }

    [Fact]
    public async Task El_papel_sale_de_la_lista_y_lo_del_driver_se_cotiza()
    {
        var (http, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        await using (var db = servicio.Base())
        {
            var registro = ImpresionesDelPos.Registro(db);
            var costos = await registro.CostosAsync(caja.SucursalId);
            costos.PaperFor(PaperSize.Carta, "Normal")!.PackPrice = 100;
            costos.PaperFor(PaperSize.Carta, "Cartulina")!.PackPrice = 1500;
            costos.PaperMarginPercent = 50;
            await registro.GuardarCostosAsync(caja.SucursalId, costos);
        }
        var driver = new DriverFalso(new JobSettings
        {
            Quality = "Standard", MediaType = "Plain", MediaSizeName = "NorthAmericaLetter", MediaWidthMm = 215.9, MediaHeightMm = 279.4, Color = false,
            Duplex = true, Copies = 3, PagesPerSheet = 4, FromPrintTicket = true,
        });
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        await using var servicios = new ServiceCollection().AddSingleton(conexion).AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta()).AddScoped<ModuloCaja>()
            .AddSingleton<IMedidorPdf>(new MedidorFalso()).AddSingleton<IOpcionesDelDriver>(driver).BuildServiceProvider();
        var sesion = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("cajero", "1111");
        await using var p = new PantallaSinNavegador(servicios);
        await p.AbrirAsync<Cotizar>(new()
        {
            [nameof(Cotizar.Caja)] = caja, [nameof(Cotizar.Sesion)] = sesion, [nameof(Cotizar.Archivo)] = new ArchivoFalso(),
        });
        await p.EsperarElementoAsync("cotizar-precio");

        // El papel, de la lista de la Configuración (como en F2): cartulina.
        var papel = await p.EsperarElementoAsync("cotizar-papel");
        var opciones = (await p.LeerAsync()).Elementos.Where(e => e.Etiqueta == "option").Select(e => PantallaSinNavegador.Limpio(e.Texto)).ToList();
        // Con lo que se cobra por hoja (2026-11-29): $15 la hoja de cartulina con 50 % del papel.
        Assert.Contains(opciones, o => o.StartsWith("Carta · Cartulina · $22.50 la hoja", StringComparison.Ordinal));
        await p.DispararAsync(papel, "onchange", new ChangeEventArgs { Value = "Carta|ThickPaper" });
        await p.EsperarAsync(t => t.Contains("cartulina"), "la cotización en cartulina");

        // El cuadro del driver: abre con lo de la pantalla y lo elegido ahí se cotiza.
        await p.OprimirAsync(await p.PorIdAsync("cotizar-driver"));
        await p.EsperarElementoAsync("cotizar-del-driver");
        Assert.Equal("ThickPaper", driver.ConQueAbrio!.MediaType);
        var texto = PantallaSinNavegador.Limpio(await p.TextoAsync());
        Assert.Contains("Del driver: carta, papel normal, calidad normal, blanco y negro, doble cara, 4 páginas por hoja, 3 copias.", texto);
        // 2 páginas, 4 por hoja, 3 copias: 3 caras en 3 hojas (una cara por copia, a doble cara).
        await p.EsperarAsync(t => t.Contains("× 3 copias"), "la cotización con lo del driver");
        Assert.Empty(p.Errores);
    }

    [Fact]
    public async Task Cancelar_el_cuadro_no_cambia_nada_y_sin_el_cuadro_no_sale_el_boton()
    {
        var (_, caja, _, _) = await ApiDeImpresoras.AbrirAsync(servicio.Fabrica);
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        var driver = new DriverFalso(null);
        await using var servicios = new ServiceCollection().AddSingleton(conexion).AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta()).AddScoped<ModuloCaja>()
            .AddSingleton<IMedidorPdf>(new MedidorFalso()).AddSingleton<IOpcionesDelDriver>(driver).BuildServiceProvider();
        var sesion = await servicios.GetRequiredService<ClienteCaja>().EntrarAsync("cajero", "1111");
        await using (var p = new PantallaSinNavegador(servicios))
        {
            await p.AbrirAsync<Cotizar>(new()
            {
                [nameof(Cotizar.Caja)] = caja, [nameof(Cotizar.Sesion)] = sesion, [nameof(Cotizar.Archivo)] = new ArchivoFalso(),
            });
            await p.EsperarElementoAsync("cotizar-precio");
            var antes = PantallaSinNavegador.Limpio((await p.PorIdAsync("cotizar-precio")).Texto);
            await p.OprimirAsync(await p.PorIdAsync("cotizar-driver"));
            Assert.NotNull(driver.ConQueAbrio);
            Assert.DoesNotContain("Del driver", PantallaSinNavegador.Limpio(await p.TextoAsync()));
            Assert.Equal(antes, PantallaSinNavegador.Limpio((await p.PorIdAsync("cotizar-precio")).Texto));
            Assert.Empty(p.Errores);
        }

        // La caja del navegador: sin el cuadro del driver.
        await using var sinDriver = new ServiceCollection().AddSingleton(conexion).AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton<IJSRuntime>(new PaginaQueContesta()).AddScoped<ModuloCaja>().AddSingleton<IMedidorPdf>(new MedidorFalso()).BuildServiceProvider();
        await using var q = new PantallaSinNavegador(sinDriver);
        await q.AbrirAsync<Cotizar>(new()
        {
            [nameof(Cotizar.Caja)] = caja, [nameof(Cotizar.Sesion)] = sesion, [nameof(Cotizar.Archivo)] = new ArchivoFalso(),
        });
        await q.EsperarElementoAsync("cotizar-precio");
        Assert.DoesNotContain((await q.LeerAsync()).Elementos, e => e.Id == "cotizar-driver");
    }
}
