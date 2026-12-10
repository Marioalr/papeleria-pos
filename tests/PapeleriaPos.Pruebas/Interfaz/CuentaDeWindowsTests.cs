using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using PapeleriaPos.Instalacion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Lo de Windows de la caja de su cuenta (auditoría 2, A6-13), en el trabajo «windows» del CI: DPAPI con crypt32 abre lo que guardaba la
/// caja de antes (ProtectedData, de la máquina) y lo de la cuenta; y el archivo del cambio que deja el instalador solo cuenta si es de un
/// administrador. Que otra cuenta de la PC no abra la llave de esta lo dice Windows (DPAPI de la cuenta); aquí no hay otra cuenta.
/// </summary>
public sealed class CuentaDeWindowsTests : IDisposable
{
    private readonly CarpetaDePrueba _carpeta = new();

    public void Dispose() => _carpeta.Dispose();

    [FactEnWindows]
    [SupportedOSPlatform("windows")]
    public void Abre_lo_que_guardaba_la_caja_de_antes_y_lo_de_la_cuenta()
    {
        var cuenta = new CuentaDeWindows();
        var llave = Encoding.UTF8.GetBytes("la-llave-de-la-caja");

        // Lo que guardaba ConfiguracionCaja antes de A6-13: ProtectedData, de la máquina, sin entropía.
        var deAntes = ProtectedData.Protect(llave, null, DataProtectionScope.LocalMachine);
        Assert.Equal(llave, cuenta.Abrir(deAntes, deLaCuenta: false));
        // Y lo de la cuenta, como ProtectedData de la cuenta.
        var deLaCuenta = cuenta.Proteger(llave, deLaCuenta: true);
        Assert.Equal(llave, ProtectedData.Unprotect(deLaCuenta, null, DataProtectionScope.CurrentUser));
        Assert.Equal(llave, cuenta.Abrir(deLaCuenta, deLaCuenta: true));
        Assert.Equal(llave, cuenta.Abrir(cuenta.Proteger(llave, deLaCuenta: false), deLaCuenta: false));

        // Lo que no es suyo no se abre, sin tronar.
        deLaCuenta[^1] ^= 0xFF;
        Assert.Null(cuenta.Abrir(deLaCuenta, deLaCuenta: true));
        Assert.Null(cuenta.Abrir([1, 2, 3], deLaCuenta: true));
        Assert.Null(cuenta.Abrir([], deLaCuenta: false));
        Assert.Null(cuenta.Abrir(ProtectedData.Protect(llave, "otra cosa"u8.ToArray(), DataProtectionScope.CurrentUser), deLaCuenta: true));
    }

    [FactEnWindows]
    [SupportedOSPlatform("windows")]
    public void El_cambio_que_deja_el_instalador_es_de_un_administrador_y_uno_cualquiera_no()
    {
        // El trabajo «windows» del CI corre como administrador, igual que el ayudante del instalador.
        Assert.True(CuentaDeWindows.EsAdministradora());
        var datos = Path.Combine(_carpeta.Ruta, "PapeleriaPos");
        // La caja de una cuenta, con su alta de antes del cambio: la de un alta nueva ya le habla a su PC, y el cambio que el instalador
        // dejó antes no es para ella (CajaDeLaCuentaTests).
        var caja = new CajaDeLaCuenta(Path.Combine(datos, "Caja"), Path.Combine(_carpeta.Ruta, "cuenta"), CambioParaLaCuenta.Carpeta(datos),
            new ProteccionDePrueba("venta"), administradora: false, CuentaDeWindows.SoloLoEscribeUnAdministrador);
        caja.GuardarEnLaCuenta(new() { ["Servicio"] = "http://192.0.2.10:5080/", ["CajaId"] = "5a1d4c3e-0000-4000-8000-000000000007" });
        CambioParaLaCuenta.Escribir(datos, new ConversionDeLaCaja(new Uri("http://192.0.2.50:5080/"), null, AltaOtraVez: false));
        var ruta = CambioParaLaCuenta.Ruta(datos);

        Assert.True(CuentaDeWindows.SoloLoEscribeUnAdministrador(ruta));
        var seguridad = new FileInfo(ruta).GetAccessControl();
        Assert.True(seguridad.AreAccessRulesProtected);
        Assert.Equal(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), seguridad.GetOwner(typeof(SecurityIdentifier)));
        var usuarios = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        var deUsuarios = seguridad.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Where(r => usuarios.Equals(r.IdentityReference)).ToList();
        Assert.NotEmpty(deUsuarios);
        Assert.All(deUsuarios, r => Assert.Equal(0, (int)(r.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.Delete))));

        // La caja lo toma: con su forma.
        Assert.Equal("http://192.0.2.50:5080/", caja.Leer().Configuracion["Servicio"]!.GetValue<string>());

        // Uno escrito como cualquier archivo (heredando los permisos de la carpeta temporal de la cuenta) no cuenta.
        var cualquiera = Path.Combine(_carpeta.Ruta, "cualquiera.json");
        File.WriteAllText(cualquiera, "{}");
        Assert.False(CuentaDeWindows.SoloLoEscribeUnAdministrador(cualquiera));
        Assert.False(CuentaDeWindows.SoloLoEscribeUnAdministrador(Path.Combine(_carpeta.Ruta, "no-existe.json")));
    }
}
