using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que el central confirmó, guardado fuera de la base (<see cref="ConfirmadoFueraDeLaBase"/>): qué devuelve sin archivo, con uno dañado o
/// con uno que no se puede abrir, cuántas épocas recuerda y qué pasa si no se puede escribir. Lo que hace el trabajo de subida con eso, en
/// <see cref="SubidaAlCentralRespuestasTests"/>.
/// </summary>
public sealed class ConfirmadoFueraDeLaBaseTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-confirmado-fuera-{Guid.NewGuid():N}");

    public ConfirmadoFueraDeLaBaseTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private string Archivo => Path.Combine(_carpeta, ConfirmadoFueraDeLaBase.NombreDelArchivo);

    private ConfirmadoFueraDeLaBase Nuevo() => new(Archivo, NullLogger<ConfirmadoFueraDeLaBase>.Instance);

    [Fact]
    public void Sin_archivo_no_hay_nada_y_anotar_lo_crea_sin_bajar_nunca_en_una_epoca()
    {
        var fuera = Nuevo();
        Assert.Null(fuera.Leer());
        var epoca = Guid.NewGuid();
        Assert.Null(fuera.Regreso(epoca, 0));

        fuera.Anotar(epoca, 100);
        fuera.Anotar(epoca, 50);
        Assert.Equal((epoca, 100L), (fuera.Leer()!.Epoca, fuera.Leer()!.Hasta));
        // Otro (al reiniciar) lee lo mismo del archivo.
        var leido = Nuevo().Leer()!;
        Assert.Equal((epoca, 100L), (leido.Epoca, leido.Hasta));
        Assert.Empty(leido.Anteriores);

        // Menos de lo confirmado en su época, o una época que ya pasó: regresó. Lo mismo o más, no.
        Assert.NotNull(fuera.Regreso(epoca, 99));
        Assert.Null(fuera.Regreso(epoca, 100));
        Assert.Null(fuera.Regreso(epoca, 120));
        var nueva = Guid.NewGuid();
        fuera.Anotar(nueva, 0);
        Assert.NotNull(fuera.Regreso(epoca, 500));
        Assert.Null(fuera.Regreso(nueva, 0));
        // Una época que nunca pasó por aquí (de otra PC, o nueva y aún sin anotar): no dice nada.
        Assert.Null(fuera.Regreso(Guid.NewGuid(), 0));
    }

    [Fact]
    public void Recuerda_las_ultimas_50_epocas_que_pasaron()
    {
        var fuera = Nuevo();
        var epocas = Enumerable.Range(0, ConfirmadoFueraDeLaBase.EpocasQueRecuerda + 5).Select(_ => Guid.NewGuid()).ToList();
        foreach (var epoca in epocas)
            fuera.Anotar(epoca, 1);

        var leido = Nuevo().Leer()!;
        Assert.Equal(epocas[^1], leido.Epoca);
        Assert.Equal(ConfirmadoFueraDeLaBase.EpocasQueRecuerda, leido.Anteriores.Count);
        // De la más nueva a la más vieja, sin la de ahora; las 5 más viejas ya no.
        Assert.Equal(epocas.SkipLast(1).Reverse().Take(ConfirmadoFueraDeLaBase.EpocasQueRecuerda), leido.Anteriores);
        Assert.NotNull(fuera.Regreso(epocas[^2], 1));
        Assert.Null(fuera.Regreso(epocas[0], 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{no es json")]
    [InlineData("null")]
    [InlineData("{\"Epoca\":\"00000000-0000-0000-0000-000000000001\",\"Hasta\":5}")]
    public void Uno_que_no_se_entiende_cuenta_como_sin_archivo_y_la_siguiente_confirmacion_lo_escribe_de_nuevo(string contenido)
    {
        File.WriteAllText(Archivo, contenido);
        var fuera = Nuevo();
        Assert.Null(fuera.Leer());
        var epoca = Guid.NewGuid();
        fuera.Anotar(epoca, 7);
        Assert.Equal((epoca, 7L), (Nuevo().Leer()!.Epoca, Nuevo().Leer()!.Hasta));
    }

    [Fact]
    public void Uno_que_esta_pero_no_se_puede_abrir_lanza_y_no_se_recuerda()
    {
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
            return; // root lo abre aunque no tenga permiso.
        var epoca = Guid.NewGuid();
        Nuevo().Anotar(epoca, 9);
        var fuera = Nuevo();
        FileStream? abierto = null;
        if (OperatingSystem.IsWindows())
            abierto = new FileStream(Archivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        else
            File.SetUnixFileMode(Archivo, UnixFileMode.None);
        try
        {
            Assert.Throws<ConfirmadoQueNoSeLeyo>(() => fuera.Leer());
            Assert.Throws<ConfirmadoQueNoSeLeyo>(() => fuera.Regreso(epoca, 0));
        }
        finally
        {
            abierto?.Dispose();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(Archivo, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        // Ya se puede: se lee (no se quedó recordado como «sin archivo»).
        Assert.Equal(9, fuera.Leer()!.Hasta);
    }

    [Fact]
    public void Si_no_se_puede_escribir_lanza_y_lo_de_antes_se_queda()
    {
        var epoca = Guid.NewGuid();
        var fuera = Nuevo();
        fuera.Anotar(epoca, 10);
        // Donde va el archivo aparte hay una carpeta: no se puede crear (así falla igual en Windows, en Linux y como root).
        Directory.CreateDirectory(Archivo + ".nuevo");
        var ex = Record.Exception(() => fuera.Anotar(epoca, 20));
        Assert.True(ex is IOException or UnauthorizedAccessException, ex?.GetType().Name);
        Assert.Equal(10, fuera.Leer()!.Hasta);
        Assert.Equal(10, Nuevo().Leer()!.Hasta);

        Directory.Delete(Archivo + ".nuevo");
        fuera.Anotar(epoca, 20);
        Assert.Equal(20, Nuevo().Leer()!.Hasta);
    }

    [Fact]
    public void No_lleva_nada_mas_que_epocas_y_numeros()
    {
        var epoca = Guid.NewGuid();
        Nuevo().Anotar(epoca, 3);
        var nombres = JsonDocument.Parse(File.ReadAllBytes(Archivo)).RootElement.EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.True(nombres.SetEquals(["Epoca", "Hasta", "Anteriores"]), string.Join(", ", nombres));
    }
}
