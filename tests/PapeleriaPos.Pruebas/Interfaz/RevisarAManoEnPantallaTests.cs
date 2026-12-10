using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Eleventa.Importacion;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Revisar una venta «a mano» sin decidir en la pantalla del puente, solo con el teclado (auditoría 2, D12): «Revisar en eleventa» abre los
/// tickets de allá que pueden ser ella y le pasa el cursor; las flechas se mueven entre ellos y «Ninguna es», Enter (una tecla nueva, no la
/// sostenida) elige y Escape cancela y regresa el cursor al botón. Lo leído en eleventa y la decisión se contestan aquí (lo demás lo prueban
/// EnvioEleventaApiTests y HistorialPorTramosConEleventaTests). Los datos son inventados.
/// </summary>
public sealed class RevisarAManoEnPantallaTests
{
    private sealed class NavegacionDePrueba : NavigationManager
    {
        public NavegacionDePrueba() => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>
    /// Contesta en lugar del servicio lo de esa venta «a mano»: sus dos tickets en eleventa (leídos «en vivo») y la decisión, que se anota
    /// (el ticket elegido, o vacío si «Ninguna es»). Lo demás va al servicio de prueba.
    /// </summary>
    private sealed class EleventaQueContesta(Guid venta) : DelegatingHandler
    {
        public List<int?> Decisiones { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
        {
            var ruta = solicitud.RequestUri!.AbsolutePath;
            if (solicitud.Method == HttpMethod.Get && ruta.EndsWith($"/a-mano/{venta}", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new RevisionAManoDto(venta, "Venta A-000001 anotada a mano",
                    [
                        new CandidatoAManoDto(30, 130, new DateTime(2026, 12, 6, 10, 4, 0), 1500, false, false),
                        new CandidatoAManoDto(31, 131, new DateTime(2026, 12, 6, 10, 6, 0), 1500, false, false),
                    ], false, null, false)),
                };
            if (solicitud.Method == HttpMethod.Post && ruta.EndsWith($"/a-mano/{venta}/decision", StringComparison.Ordinal))
            {
                Decisiones.Add((await solicitud.Content!.ReadFromJsonAsync<SolicitudDecisionAMano>(ct))!.Ticket);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            return await base.SendAsync(solicitud, ct);
        }
    }

    private static ServiceProvider Servicios(ServicioDePrueba servicio, CajaDto caja, PaginaQueContesta pagina, EleventaQueContesta eleventa)
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/"), CajaId = caja.Id };
        return new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(new ClienteCaja(servicio.Fabrica.CreateClient(), conexion))
            .AddSingleton(sp => new ClientePuente(servicio.Fabrica.CreateDefaultClient(new Uri("http://localhost/"), eleventa), conexion, sp.GetRequiredService<ClienteCaja>().Sesion))
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .AddSingleton(new RendimientoCaja())
            .AddSingleton(new InstalacionDeLaCaja(null))
            .AddSingleton<NavigationManager>(new NavegacionDePrueba())
            .BuildServiceProvider();
    }

    [Fact]
    public async Task Una_venta_a_mano_se_revisa_con_las_flechas_enter_y_escape()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync(("Eleventa:Activo", "true"), ("Eleventa:Escribir", "true"));
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single();
        var cajero = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("cajero", "1111")));
        var dueno = await Leer<SesionDto>(await http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));
        var turno = await Leer<TurnoDto>(await http.PostAsJsonAsync("api/turnos", new SolicitudTurno(caja.Id, cajero.UsuarioId, 50000)));
        var ticket = await Leer<TicketDto>(await http.PostAsJsonAsync("api/ventas", new SolicitudCobro(caja.Id, turno.Id, cajero.UsuarioId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", 1500)], [new CobroSolicitado(FormaPago.Efectivo, 2000)])));
        var venta = ticket.VentaId!.Value;
        // Como la deja la vuelta del historial cuando dos tickets de eleventa podían ser ella.
        await using (var db = servicio.Base())
        {
            db.MapeosImportacion.Add(new MapeoImportacion
            {
                Origen = SincronizacionEleventa.Origen, Entidad = HistorialPorTramos.EntidadAManoSinDecidir, IdOrigen = venta.ToString("N"), IdNuevo = venta,
            });
            await db.SaveChangesAsync();
        }
        var pagina = new PaginaQueContesta();
        var eleventa = new EleventaQueContesta(venta);
        await using var p = new PantallaSinNavegador(Servicios(servicio, caja, pagina, eleventa));
        await p.AbrirAsync<PuenteEleventa>(new() { [nameof(PuenteEleventa.Caja)] = caja, [nameof(PuenteEleventa.Sesion)] = dueno });
        await p.EsperarAsync(t => t.Contains("por revisar"), "el aviso del puente");
        await p.OprimirAsync(await p.ElementoAsync(e => e.Clase?.Contains("vn-chip-estado") == true, "el aviso del puente"));
        var revisar = $"amano-{venta}-revisar";
        var elegir = $"amano-{venta}-elegir";
        async Task<int> CursorAsync() =>
            (await p.LeerAsync()).Elementos.FindIndex(x => x.Id?.StartsWith($"amano-{venta}-op-", StringComparison.Ordinal) == true && x.Clase?.Contains("activa") == true)
            - (await p.LeerAsync()).Elementos.FindIndex(x => x.Id == $"amano-{venta}-op-0");

        // Abre la revisión y le pasa el cursor: los dos tickets y «Ninguna es», con el cursor en el primero.
        await p.OprimirAsync(await p.EsperarElementoAsync(revisar));
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#{elegir}");
        Assert.Equal(["Es esta: #130 · 06/12 10:04 · $15.00", "Es esta: #131 · 06/12 10:06 · $15.00", "Ninguna es"],
            (await p.LeerAsync()).Elementos.Where(x => x.Id?.StartsWith($"amano-{venta}-op-", StringComparison.Ordinal) == true).Select(x => x.Texto.Trim()));
        Assert.Equal(0, await CursorAsync());

        // Las flechas se mueven y no se salen de la lista.
        await p.TeclaAsync(elegir, "ArrowDown");
        await p.TeclaAsync(elegir, "ArrowDown");
        await p.TeclaAsync(elegir, "ArrowDown");
        Assert.Equal(2, await CursorAsync());
        await p.TeclaAsync(elegir, "ArrowUp");
        Assert.Equal(1, await CursorAsync());

        // Escape cancela y regresa el cursor al botón; no se decide nada.
        await p.TeclaAsync(elegir, "Escape");
        Assert.Contains(pagina.Llamadas, l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#{revisar}");
        Assert.DoesNotContain((await p.LeerAsync()).Elementos, x => x.Id == elegir);
        Assert.Empty(eleventa.Decisiones);

        // El Enter sostenido no elige; uno nuevo sí: el segundo ticket.
        await p.OprimirAsync(await p.PorIdAsync(revisar));
        await p.TeclaAsync(elegir, "ArrowDown");
        await p.DispararAsync(await p.PorIdAsync(elegir), "onkeydown", new KeyboardEventArgs { Key = "Enter", Repeat = true });
        Assert.Empty(eleventa.Decisiones);
        var alBoton = pagina.Llamadas.Count(l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#{revisar}");
        await p.TeclaAsync(elegir, "Enter");
        Assert.Equal([31], eleventa.Decisiones);
        // Ya decidida, el cursor va a su «Volver a decidir» (el mismo botón), no a ninguna parte.
        Assert.Equal(alBoton + 1, pagina.Llamadas.Count(l => l.Funcion == "enfocar" && l.Argumentos?[0] as string == $"#{revisar}"));

        // «Ninguna es», al final (End).
        await p.OprimirAsync(await p.EsperarElementoAsync(revisar));
        await p.TeclaAsync(elegir, "End");
        await p.TeclaAsync(elegir, "Enter");
        Assert.Equal([31, null], eleventa.Decisiones);
        Assert.Empty(p.Errores);
    }
}
