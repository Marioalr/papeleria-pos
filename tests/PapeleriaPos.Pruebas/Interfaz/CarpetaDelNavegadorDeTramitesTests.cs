using PapeleriaPos.Interfaz;
using PapeleriaPos.Pruebas.Instalacion;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La carpeta del navegador propio del panel de los trámites (PR #379) se vacía entera al abrir la caja, o se deja entera: nunca a medias.
/// Todo en una carpeta temporal, nunca en la de la PC.
/// </summary>
public sealed class CarpetaDelNavegadorDeTramitesTests : IDisposable
{
    private readonly string _raiz = Directory.CreateTempSubdirectory("navegador-tramites-").FullName;

    private string Carpeta => Path.Combine(_raiz, "PapeleriaPos", "tramites-navegador");

    private string DeLosTramites => Path.Combine(_raiz, "PapeleriaPos", "tramites");

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows() && Directory.Exists(Path.Combine(_raiz, "PapeleriaPos")))
            File.SetUnixFileMode(Path.Combine(_raiz, "PapeleriaPos"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(_raiz, recursive: true);
    }

    private void Llenar()
    {
        Directory.CreateDirectory(Path.Combine(Carpeta, "EBWebView", "Default"));
        File.WriteAllText(Path.Combine(Carpeta, "EBWebView", "Local State"), "{}");
        File.WriteAllText(Path.Combine(Carpeta, "EBWebView", "Default", "Preferences"), "{}");
        Directory.CreateDirectory(Path.Combine(DeLosTramites, "T-0042"));
        File.WriteAllText(Path.Combine(DeLosTramites, "T-0042", "T-0042.pdf"), "%PDF-");
    }

    [Fact]
    public void Al_arrancar_la_vacia_entera_y_no_toca_la_de_los_documentos()
    {
        Llenar();

        Assert.Null(CarpetaDelNavegadorDeTramites.VaciarAlArrancar(Carpeta));

        Assert.False(Directory.Exists(Carpeta));
        // Nada apartado se queda.
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_raiz, "PapeleriaPos"), "tramites-navegador*"));
        // La de los documentos de los trámites es de ArchivosDeTramites.LimpiarAlArrancar: esta no la toca.
        Assert.True(File.Exists(Path.Combine(DeLosTramites, "T-0042", "T-0042.pdf")));
    }

    [FactConEnlaces]
    public void Un_vinculo_adentro_se_quita_sin_borrar_a_lo_que_apunta()
    {
        Llenar();
        var afuera = Path.Combine(_raiz, "afuera");
        Directory.CreateDirectory(afuera);
        File.WriteAllText(Path.Combine(afuera, "importante.txt"), "no se borra");
        Directory.CreateSymbolicLink(Path.Combine(Carpeta, "EBWebView", "vinculo"), afuera);
        File.CreateSymbolicLink(Path.Combine(Carpeta, "archivo-vinculo"), Path.Combine(afuera, "importante.txt"));

        Assert.Null(CarpetaDelNavegadorDeTramites.VaciarAlArrancar(Carpeta));

        Assert.False(Directory.Exists(Carpeta));
        Assert.Equal("no se borra", File.ReadAllText(Path.Combine(afuera, "importante.txt")));
    }

    [Fact]
    public void Lo_que_quedo_apartado_de_antes_tambien_se_borra()
    {
        Llenar();
        var deAntes = Carpeta + ".borrando-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Path.Combine(deAntes, "EBWebView"));
        File.WriteAllText(Path.Combine(deAntes, "EBWebView", "Local State"), "{}");

        Assert.Null(CarpetaDelNavegadorDeTramites.VaciarAlArrancar(Carpeta));

        Assert.False(Directory.Exists(deAntes));
        Assert.False(Directory.Exists(Carpeta));
    }

    [FactSoloUnix]
    public void Si_no_se_puede_apartar_se_deja_entera_y_lo_dice_sin_datos()
    {
        // En Windows, lo que no deja apartarla es un navegador que todavía la tiene abierta; aquí, que no se pueda escribir donde está.
        Llenar();
        if (OperatingSystem.IsWindows())
            return;
        File.SetUnixFileMode(Path.Combine(_raiz, "PapeleriaPos"), UnixFileMode.UserRead | UnixFileMode.UserExecute);

        var dijo = CarpetaDelNavegadorDeTramites.VaciarAlArrancar(Carpeta);

        Assert.StartsWith("Trámites: la carpeta del navegador del panel sigue en uso", dijo);
        // Entera, como estaba.
        Assert.True(File.Exists(Path.Combine(Carpeta, "EBWebView", "Local State")));
        Assert.True(File.Exists(Path.Combine(Carpeta, "EBWebView", "Default", "Preferences")));
    }

    [Fact]
    public void Sin_carpeta_no_hace_nada()
    {
        Assert.Null(CarpetaDelNavegadorDeTramites.VaciarAlArrancar(Carpeta));
        Assert.False(Directory.Exists(Carpeta));
    }
}

/// <summary>Solo donde los permisos son de Unix (Linux, el CI «linux»): ahí se puede impedir que se aparte una carpeta.</summary>
public sealed class FactSoloUnixAttribute : FactAttribute
{
    public FactSoloUnixAttribute()
    {
        if (OperatingSystem.IsWindows())
            Skip = "En Windows lo que impide apartar la carpeta es un navegador vivo, no los permisos de Unix.";
    }
}
