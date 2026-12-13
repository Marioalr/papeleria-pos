using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// El PDF del plan B (el que bajó Edge, elegido en Descargas) cuando la caja se cierra antes de entregarlo (auditoría 2, A6-19): al abrirla
/// otra vez se borra con lo demás del trámite, si sigue siendo el mismo archivo. Terminar el trámite sin entregarlo lo deja donde estaba, como
/// siempre (Esc).
/// </summary>
public sealed class PdfDeDescargasAlAbrirTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"descargas-al-abrir-{Guid.NewGuid():N}");
    private readonly RelojFijo _reloj = new(new DateTimeOffset(2026, 10, 31, 17, 0, 0, TimeSpan.Zero));
    private readonly PanelDeTramitesFalso _panel = new();

    private string Descargas => Path.Combine(_carpeta, "Descargas");

    private string CarpetaDeTramites => Path.Combine(_carpeta, "tramites");

    public void Dispose()
    {
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    private TramiteEnCurso Tramite() =>
        new(Tramites.Curp, "T-0042", _panel, new ArchivosDeTramites(CarpetaDeTramites), () => Task.FromResult<string?>(null), null,
            new RegistroDiario(Path.Combine(_carpeta, "registros"), "caja", reloj: _reloj), _reloj);

    /// <summary>Un trámite abierto en Edge con el PDF que bajó elegido en Descargas, todavía sin entregar.</summary>
    private async Task<(TramiteEnCurso Tramite, string DeEdge)> ElegidoEnDescargasAsync()
    {
        _panel.CarpetaDeDescargas = Descargas;
        var tramite = Tramite();
        await tramite.AbrirAsync();
        tramite.AbrirEnElNavegador();
        Directory.CreateDirectory(Descargas);
        var deEdge = Path.Combine(Descargas, "CURP_ABCD000000HDFXXX00.pdf");
        File.WriteAllBytes(deEdge, PanelDeTramitesFalso.Pdf);
        _panel.Descargado = deEdge;
        await tramite.ElegirPdfDescargadoAsync();
        Assert.Equal(EstadoTramite.Listo, tramite.Estado);
        Assert.True(File.Exists(deEdge));
        return (tramite, deEdge);
    }

    [Fact]
    public async Task Si_la_caja_se_cierra_antes_de_entregarlo_al_abrirla_se_borra_de_descargas()
    {
        var (_, deEdge) = await ElegidoEnDescargasAsync();
        var otro = Path.Combine(Descargas, "factura.pdf");
        File.WriteAllText(otro, "otro documento");

        // La caja se cerró con el trámite a la mitad. Al abrirla otra vez:
        Assert.Equal(1, new ArchivosDeTramites(CarpetaDeTramites).LimpiarAlArrancar());

        Assert.False(File.Exists(deEdge));
        Assert.False(Directory.Exists(Path.Combine(CarpetaDeTramites, "T-0042")));
        // Lo demás de Descargas no se toca.
        Assert.True(File.Exists(otro));
    }

    [Fact]
    public async Task Si_en_descargas_ya_hay_otro_archivo_con_ese_nombre_no_se_borra()
    {
        var (_, deEdge) = await ElegidoEnDescargasAsync();
        // Edge bajó después otro con el mismo nombre (el primero ya no estaba): no es el del trámite.
        File.Delete(deEdge);
        File.WriteAllText(deEdge, "otro PDF, bajado después");

        new ArchivosDeTramites(CarpetaDeTramites).LimpiarAlArrancar();

        Assert.True(File.Exists(deEdge));
    }

    [Fact]
    public async Task Terminar_sin_entregarlo_lo_deja_donde_estaba()
    {
        var (tramite, deEdge) = await ElegidoEnDescargasAsync();

        await tramite.TerminarAsync();
        new ArchivosDeTramites(CarpetaDeTramites).LimpiarAlArrancar();

        Assert.True(File.Exists(deEdge));
    }

    [Fact]
    public void Lo_olvidado_no_se_borra_aunque_la_carpeta_del_tramite_se_quede()
    {
        var archivos = new ArchivosDeTramites(CarpetaDeTramites);
        Directory.CreateDirectory(Descargas);
        var deEdge = Path.Combine(Descargas, "CURP_ABCD000000HDFXXX00.pdf");
        File.WriteAllBytes(deEdge, PanelDeTramitesFalso.Pdf);
        archivos.AnotarDescargado("T-0042", deEdge);
        File.WriteAllBytes(archivos.DocumentoDe("T-0042"), PanelDeTramitesFalso.Pdf);

        // Terminó sin entregarlo, pero su carpeta no se pudo borrar (otro programa la tenía abierta).
        archivos.OlvidarDescargado("T-0042");
        Assert.True(Directory.Exists(archivos.CarpetaDe("T-0042")));
        new ArchivosDeTramites(CarpetaDeTramites).LimpiarAlArrancar();

        Assert.True(File.Exists(deEdge));
        Assert.False(Directory.Exists(archivos.CarpetaDe("T-0042")));
    }

    [Fact]
    public async Task Si_se_elige_un_archivo_que_no_abre_no_se_borra_al_abrir()
    {
        _panel.CarpetaDeDescargas = Descargas;
        _panel.PaginasDelPdf = null;
        var tramite = Tramite();
        await tramite.AbrirAsync();
        tramite.AbrirEnElNavegador();
        Directory.CreateDirectory(Descargas);
        var malo = Path.Combine(Descargas, "no-abre.pdf");
        File.WriteAllText(malo, "no es pdf");
        _panel.Descargado = malo;
        await tramite.ElegirPdfDescargadoAsync();
        Assert.Equal(EstadoTramite.NoAbre, tramite.Estado);

        new ArchivosDeTramites(CarpetaDeTramites).LimpiarAlArrancar();

        Assert.True(File.Exists(malo));
    }
}
