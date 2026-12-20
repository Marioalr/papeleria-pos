using Microsoft.Extensions.Configuration;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Remanente 1C/1D («puede esperar» de #323/#326): cuando <c>Respaldos:Carpeta</c> es relativa, <see cref="RutasServicio.CarpetaRespaldos"/>
/// la resuelve junto a la carpeta de la base (igual que los scripts), no respecto al directorio actual del proceso.
/// </summary>
public sealed class RespaldosRelativosTests
{
    [Fact]
    public void Respaldos_carpeta_relativa_se_resuelve_junto_a_la_base_y_no_al_directorio_actual()
    {
        var carpetaBase = Path.Combine(Path.GetTempPath(), $"pos-carpeta-base-{Guid.NewGuid():N}");
        var cadena = $"Data Source={Path.Combine(carpetaBase, "pos.db")};Pooling=False";

        var conRelativa = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Respaldos:Carpeta"] = Path.Combine("copias", "locales") })
            .Build();
        Assert.Equal(Path.GetFullPath(Path.Combine(carpetaBase, "copias", "locales")), RutasServicio.CarpetaRespaldos(conRelativa, cadena));

        var conSoloNombre = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Respaldos:Carpeta"] = "respaldos" })
            .Build();
        Assert.Equal(Path.GetFullPath(Path.Combine(carpetaBase, "respaldos")), RutasServicio.CarpetaRespaldos(conSoloNombre, cadena));

        var absoluta = Path.Combine(Path.GetTempPath(), "respaldos-absolutos");
        var conAbsoluta = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Respaldos:Carpeta"] = absoluta })
            .Build();
        Assert.Equal(absoluta, RutasServicio.CarpetaRespaldos(conAbsoluta, cadena));

        var sinValor = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Respaldos:Carpeta"] = "   " })
            .Build();
        Assert.Equal(Path.Combine(carpetaBase, "respaldos"), RutasServicio.CarpetaRespaldos(sinValor, cadena));
    }
}
