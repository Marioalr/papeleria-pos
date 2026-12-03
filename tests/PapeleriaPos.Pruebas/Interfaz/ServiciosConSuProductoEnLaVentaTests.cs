using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Impresiones.Contratos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Los servicios registrados en la venta (el dueño, 2026-12-02): al elegir en F2 un recibo marcado y una impresión suelta, el ticket enseña dos
/// líneas (el recibo con el nombre de su producto y «Impresiones»); Supr en la del recibo quita del ticket solo su impresión. Un ticket en espera
/// se vuelve a armar igual, y si su producto ya no está, en «Impresiones». Precios inventados.
/// </summary>
public sealed class ServiciosConSuProductoEnLaVentaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>, IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-servicios-producto-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    private static Task TeclaAsync(VentaConCopia v, string tecla) => v.Pantalla.Dispatcher.InvokeAsync(() => v.Venta.Tecla(tecla, null));

    /// <summary>El producto RECIBO del catálogo de prueba (las pruebas de la clase comparten el servicio): se da de alta la primera vez.</summary>
    private async Task<Guid> ReciboAsync()
    {
        await using (var db = servicio.Base())
            if (await db.CodigosBarras.Where(c => c.Codigo == "RECIBO").Select(c => (Guid?)c.Presentacion!.VarianteId).FirstOrDefaultAsync() is { } ya)
                return ya;
        return await ServiciosConSuProductoApiTests.ProductoAsync(servicio, "Recibo de luz", "RECIBO", 2500);
    }

    [Fact]
    public async Task El_recibo_va_en_su_linea_y_Supr_en_ella_quita_solo_su_impresion()
    {
        // El producto, antes de abrir la caja: así va en su copia del catálogo.
        await ReciboAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var delRecibo = ApiDeImpresoras.Trabajo(caja, "recibo_cfe de prueba.pdf", 1, DateTime.UtcNow.AddMinutes(-2), null);
        var suelta = ApiDeImpresoras.Trabajo(caja, "Tarea suelta de prueba.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", delRecibo));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", suelta));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/servicio",
            new SolicitudServicioImpresion(v.Cajero.UsuarioId, [delRecibo.Id], "recibo-cfe", null, 2000)));
        var (tarjetaRecibo, tarjetaSuelta) = ($"imp-m{delRecibo.Id:N}", $"imp-m{suelta.Id:N}");

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjetaRecibo);
        await v.Pantalla.TeclaAsync(tarjetaSuelta, " ");
        await v.Pantalla.TeclaAsync(tarjetaRecibo, " ");
        await v.Pantalla.TeclaAsync(tarjetaRecibo, "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 2, "las dos líneas");

        var renglones = await VentaConCopia.RenglonesAsync(v.Pantalla);
        Assert.StartsWith("1 Recibo de luz", renglones[0], StringComparison.Ordinal);
        Assert.Contains("$20.00", renglones[0]);
        Assert.StartsWith("1 Impresiones (1)", renglones[1], StringComparison.Ordinal);

        // En la del recibo (↑ desde «Impresiones»), Supr: sale del ticket solo su impresión.
        await TeclaAsync(v, "ArrowUp");
        await TeclaAsync(v, "Delete");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "solo «Impresiones»");
        Assert.StartsWith("1 Impresiones (1)", (await VentaConCopia.RenglonesAsync(v.Pantalla)).Single(), StringComparison.Ordinal);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Revisión del PR #310: un recibo marcado en dos impresiones se cobra completo. Espacio en una elige también la otra (su chip lo dice) y
    /// quitarla quita las dos; Enter manda las dos al ticket, en una línea de un RECIBO.
    /// </summary>
    [Fact]
    public async Task Elegir_una_impresion_del_recibo_elige_sus_hermanas_y_quitarla_las_quita()
    {
        await ReciboAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var frente = ApiDeImpresoras.Trabajo(caja, "recibo_cfe frente de prueba.pdf", 1, DateTime.UtcNow.AddMinutes(-2), null);
        var vuelta = ApiDeImpresoras.Trabajo(caja, "recibo_cfe vuelta de prueba.pdf", 1, DateTime.UtcNow.AddMinutes(-1), null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", frente));
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", vuelta));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/servicio",
            new SolicitudServicioImpresion(v.Cajero.UsuarioId, [frente.Id, vuelta.Id], "recibo-cfe", null, 2000)));
        var (tarjetaFrente, tarjetaVuelta) = ($"imp-m{frente.Id:N}", $"imp-m{vuelta.Id:N}");
        async Task<(string, string)> ElegidasAsync() =>
            ((await v.Pantalla.PorIdAsync(tarjetaFrente)).Atributos["aria-checked"]?.ToString()!, (await v.Pantalla.PorIdAsync(tarjetaVuelta)).Atributos["aria-checked"]?.ToString()!);

        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjetaFrente);
        Assert.Contains("las 2 juntas", PantallaSinNavegador.Limpio((await v.Pantalla.PorIdAsync(tarjetaFrente)).Texto));

        await v.Pantalla.TeclaAsync(tarjetaFrente, " ");
        Assert.Equal(("true", "true"), await ElegidasAsync());
        Assert.Contains("2 elegidas · $20.00", await v.Pantalla.TextoAsync());
        await v.Pantalla.TeclaAsync(tarjetaVuelta, " ");
        Assert.Equal(("false", "false"), await ElegidasAsync());

        await v.Pantalla.TeclaAsync(tarjetaVuelta, " ");
        await v.Pantalla.TeclaAsync(tarjetaVuelta, "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "la línea del recibo");
        var renglon = (await VentaConCopia.RenglonesAsync(v.Pantalla)).Single();
        Assert.StartsWith("1 Recibo de luz", renglon, StringComparison.Ordinal);
        // Lo que se cobró por pieza, no su lista.
        Assert.DoesNotContain("$25.00", renglon);
        Assert.Empty(v.Pantalla.Errores);
    }

    /// <summary>
    /// Revisión del PR #310: la caja enseña la línea del recibo, pero su producto se apagó en el servicio antes de cobrar. El cobro decide: se cobra
    /// en «Impresiones», con el mismo total, sin error.
    /// </summary>
    [Fact]
    public async Task Si_el_servicio_ya_no_tiene_su_producto_al_cobrar_la_caja_cobra_en_impresiones()
    {
        var recibo = await ReciboAsync();
        var http = servicio.Fabrica.CreateClient();
        var caja = (await http.GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First();
        var delRecibo = ApiDeImpresoras.Trabajo(caja, "recibo_cfe que se apaga.pdf", 1, DateTime.UtcNow, null);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync("api/impresiones", delRecibo));
        await using var v = await VentaConCopia.AbrirAsync(servicio, _baseLocal);
        await ApiDeImpresoras.Leer<object>(await http.PostAsJsonAsync($"api/sucursales/{caja.SucursalId}/impresiones/servicio",
            new SolicitudServicioImpresion(v.Cajero.UsuarioId, [delRecibo.Id], "recibo-cfe", null, 2000)));
        var tarjeta = $"imp-m{delRecibo.Id:N}";
        await TeclaAsync(v, "F2");
        await v.Pantalla.EsperarElementoAsync(tarjeta);
        await v.Pantalla.TeclaAsync(tarjeta, "Enter");
        await CajaConVariasImpresoras.EsperarAsync(async () => (await VentaConCopia.RenglonesAsync(v.Pantalla)).Count == 1, "la línea del recibo");
        Assert.StartsWith("1 Recibo de luz", (await VentaConCopia.RenglonesAsync(v.Pantalla)).Single(), StringComparison.Ordinal);

        // Se apaga en el servicio; la caja todavía no lo sabe.
        await using (var db = servicio.Base())
        {
            (await db.Variantes.SingleAsync(x => x.Id == recibo)).Activa = false;
            await db.SaveChangesAsync();
        }
        await servicio.CatalogoAlDiaAsync();
        await TeclaAsync(v, "F12");
        await v.Pantalla.OprimirAsync(await v.Pantalla.BotonAsync("Cobrar exacto")).WaitAsync(TimeSpan.FromSeconds(20));
        await v.Pantalla.EsperarAsync(t => System.Text.RegularExpressions.Regex.IsMatch(t, @"Venta \S+ cobrada"), "cobrada");

        var ticket = (await http.GetFromJsonAsync<TicketDto>($"api/cajas/{v.Caja.Id}/ultimo-ticket"))!;
        var linea = Assert.Single(ticket.Lineas);
        Assert.Equal(("Impresiones", 2000L), (linea.Descripcion, ticket.TotalCentavos));
        Assert.Empty(v.Pantalla.Errores);
        // Para las demás pruebas de la clase, el recibo vuelve.
        await using (var db = servicio.Base())
        {
            (await db.Variantes.SingleAsync(x => x.Id == recibo)).Activa = true;
            await db.SaveChangesAsync();
        }
        await servicio.CatalogoAlDiaAsync();
    }

    [Fact]
    public void En_espera_vuelve_en_su_linea_y_sin_su_producto_en_impresiones()
    {
        var recibo = new ImpresionPorCobrarDto(Ids.Nuevo(), "recibo_cfe.pdf", "CAJA2", DateTime.Now, 1, 1, false, "Carta", 2000, null, null, null,
            Servicio: new ServicioDeImpresionDto(Guid.NewGuid(), "recibo-cfe", "Recibo de CFE", null, 2000, 300, 1));
        var suelta = new ImpresionPorCobrarDto(Ids.Nuevo(), "Tarea.pdf", "CAJA2", DateTime.Now, 1, 1, false, "Carta", 400, null, null, null);
        var producto = new ProductoDelServicio("Recibo de luz", new ImpresionesComoProducto(Ids.Nuevo(), Ids.Nuevo(), PapeleriaPos.Nucleo.Catalogo.UnidadBase.Pieza, 2500),
            false);
        var venta = new Venta { TurnoId = Guid.NewGuid(), Serie = "A" };
        ImpresionesDelTicket.Fijar(venta, [recibo, suelta], [], c => c == "RECIBO" ? producto : null);
        Assert.Equal([("Recibo de luz", 2000L), ("Impresiones", 400L)], venta.Lineas.Select(l => (l.Descripcion, l.ImporteCentavos)));
        Assert.Equal("Impresiones (1)", ImpresionesDelTicket.Renglon(venta.Lineas[1], [recibo, suelta], [], ["recibo-cfe"]));

        var guardado = TicketsEnEspera.Guardar(venta, new Dictionary<Guid, ProductoVentaDto>(), [recibo, suelta], null, null, false);
        // Lo que se manda al cobrar no lleva ninguna de las dos: el servicio las arma con los trabajos.
        Assert.Empty(guardado.Lineas);

        var conProducto = new Venta { TurnoId = Guid.NewGuid(), Serie = "A" };
        Assert.Equal(0, TicketsEnEspera.Rearmar(guardado, conProducto, c => c == "RECIBO" ? producto : null));
        Assert.Equal(["Recibo de luz", "Impresiones"], conProducto.Lineas.Select(l => l.Descripcion));

        // Su producto se apagó mientras esperaba: todo en «Impresiones», con el mismo total.
        var sinProducto = new Venta { TurnoId = Guid.NewGuid(), Serie = "A" };
        Assert.Equal(0, TicketsEnEspera.Rearmar(guardado, sinProducto, _ => null));
        Assert.Equal([("Impresiones", 2400L)], sinProducto.Lineas.Select(l => (l.Descripcion, l.ImporteCentavos)));
    }
}
