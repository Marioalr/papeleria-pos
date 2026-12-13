using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PapeleriaPos.Interfaz;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Como DPAPI, para las pruebas: lo de la máquina lo abre cualquier cuenta; lo de una cuenta, solo esa cuenta. Lo de verdad (crypt32)
/// lo prueba <see cref="CuentaDeWindowsTests"/> en el trabajo «windows» del CI.
/// </summary>
internal sealed class ProteccionDePrueba(string cuenta) : IProteccionDeLaCaja
{
    public byte[] Proteger(byte[] datos, bool deLaCuenta) => [.. Encoding.UTF8.GetBytes(Marca(deLaCuenta)), .. datos];

    public byte[]? Abrir(byte[] cifrado, bool deLaCuenta)
    {
        var marca = Encoding.UTF8.GetBytes(Marca(deLaCuenta));
        return cifrado.AsSpan().StartsWith(marca) ? cifrado[marca.Length..] : null;
    }

    private string Marca(bool deLaCuenta) => deLaCuenta ? $"cuenta:{cuenta}:" : "maquina:";
}

/// <summary>
/// La caja de su cuenta de Windows (auditoría 2, A6-13; docs/propuestas/sesion-y-tls.md, «De quién es la caja en Windows»): la primera
/// cuenta común que la abre se queda con su alta y su copia, cifrada solo para ella; otra cuenta de la PC no las lee y pide su alta; una
/// administradora sigue con la carpeta común y la franja lo dice; y lo que cambia el instalador al terminar una mudanza lo toma la caja una
/// vez, solo si lo escribió un administrador.
/// </summary>
public sealed class CajaDeLaCuentaTests : IDisposable
{
    private const string CajaId = "5a1d4c3e-0000-4000-8000-000000000007";

    /// <summary>De documentación (TEST-NET): la caja principal de antes y la PC a donde se llevó la base.</summary>
    private const string Servicio = "http://192.0.2.10:5080/";

    private const string Mudada = "http://192.0.2.50:5080/";

    private const string Impresora = "tcp://192.0.2.100:9100";

    private static readonly string[] DeLaCopia = ["", "-wal", "-shm", ".en-uso"];

    private readonly CarpetaDePrueba _carpeta = new();
    private readonly List<string> _registro = [];

    /// <summary>Si el archivo del cambio es de un administrador (en Windows lo dice su dueño y sus permisos).</summary>
    private bool _delAdministrador = true;

    public void Dispose() => _carpeta.Dispose();

    private string Comun => Path.Combine(_carpeta.Ruta, "ProgramData", "Caja");

    private string DelInstalador => Path.Combine(_carpeta.Ruta, "ProgramData", "Instalador");

    private string DeLaCuenta(string cuenta) => Path.Combine(_carpeta.Ruta, "Perfiles", cuenta, "PapeleriaPos", "Caja");

    private string ComunJson => Path.Combine(Comun, CajaDeLaCuenta.Archivo);

    private string PropiaJson(string cuenta = "venta") => Path.Combine(DeLaCuenta(cuenta), CajaDeLaCuenta.Archivo);

    private CajaDeLaCuenta Caja(string cuenta = "venta", bool administradora = false, string? porOmision = null) =>
        new(Comun, DeLaCuenta(cuenta), DelInstalador, new ProteccionDePrueba(cuenta), administradora, _ => _delAdministrador, _registro.Add, porOmision);

    private static string Cifrada(string llave, string cuenta, bool deLaCuenta) =>
        Convert.ToBase64String(new ProteccionDePrueba(cuenta).Proteger(Encoding.UTF8.GetBytes(llave), deLaCuenta));

    private static string? Abierta(JsonNode? cifrada, string cuenta, bool deLaCuenta) =>
        cifrada is null ? null
            : new ProteccionDePrueba(cuenta).Abrir(Convert.FromBase64String(cifrada.GetValue<string>()), deLaCuenta) is { } abierta
                ? Encoding.UTF8.GetString(abierta)
                : null;

    /// <summary>Como la deja hoy la caja en la carpeta común: con lo del instalador, su alta (la llave cifrada para toda la PC) y su confianza.</summary>
    private static JsonObject ConAlta() => new()
    {
        ["Servicio"] = Servicio,
        ["CajaId"] = CajaId,
        ["Impresora"] = Impresora,
        ["ColaImpresion"] = "Cola de prueba",
        ["LlaveProtegida"] = Cifrada("la-llave", "nadie", deLaCuenta: false),
        ["LlavePorEstrenarProtegida"] = Cifrada("la-por-estrenar", "nadie", deLaCuenta: false),
        ["LlaveDelServicio"] = "LLAVE-DEL-SERVICIO",
        ["DireccionDeConfianza"] = Servicio,
        ["LlaveNueva"] = true,
        ["YaHabloTls"] = true,
        ["Lector"] = new JsonObject { ["Puerto"] = "COM3", ["Baudios"] = 9600 },
    };

    private void EscribirLaComun(JsonObject configuracion)
    {
        Directory.CreateDirectory(Comun);
        File.WriteAllText(ComunJson, configuracion.ToJsonString());
    }

    private void ConSuCopia(params string[] finales)
    {
        foreach (var final in finales)
            File.WriteAllText(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal + final), "copia" + final);
    }

    private static JsonObject Leer(string ruta) => (JsonObject)JsonNode.Parse(File.ReadAllText(ruta))!;

    /// <summary>La caja de hoy, ya pasada a la cuenta «venta».</summary>
    private void Pasada()
    {
        EscribirLaComun(ConAlta());
        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, Caja().Leer().Donde);
    }

    /// <summary>Como lo deja el instalador al terminar una mudanza (CambioParaLaCuenta, con la misma forma).</summary>
    private void DejarElCambio(string id, string servicio, string? llaveDelServicio, bool altaOtraVez)
    {
        Directory.CreateDirectory(DelInstalador);
        File.WriteAllText(Path.Combine(DelInstalador, CajaDeLaCuenta.ArchivoDelCambio),
            JsonSerializer.Serialize(new CambioDeLaCaja(id, servicio, llaveDelServicio, altaOtraVez)));
    }

    // ── Pasarla a la cuenta ──

    [Fact]
    public void La_primera_cuenta_comun_que_la_abre_se_queda_con_su_llave_y_su_copia()
    {
        EscribirLaComun(ConAlta());
        ConSuCopia(DeLaCopia);

        var leida = Caja().Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, leida.Donde);
        Assert.Equal(Path.Combine(DeLaCuenta("venta"), CajaDeLaCuenta.BaseLocal), leida.BaseLocal);
        Assert.Null(leida.Aviso);
        // La copia, entera (con su diario y su marca de «se cerró a la mitad»), en el perfil; en la común ya no.
        foreach (var final in DeLaCopia)
        {
            Assert.Equal("copia" + final, File.ReadAllText(leida.BaseLocal + final));
            Assert.False(File.Exists(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal + final)), final);
        }
        // En el perfil, solo lo del alta y la confianza; las llaves, cifradas otra vez solo para la cuenta.
        var propia = Leer(PropiaJson());
        Assert.Equal(["CajaId", "DireccionDeConfianza", "LlaveDelServicio", "LlaveNueva", "LlavePorEstrenarProtegida", "LlaveProtegida", "Servicio", "YaHabloTls"],
            propia.Select(p => p.Key).Order(StringComparer.Ordinal));
        Assert.Equal("la-llave", Abierta(propia["LlaveProtegida"], "venta", deLaCuenta: true));
        Assert.Equal("la-por-estrenar", Abierta(propia["LlavePorEstrenarProtegida"], "venta", deLaCuenta: true));
        Assert.Null(Abierta(propia["LlaveProtegida"], "venta", deLaCuenta: false));
        // En la común: lo del instalador, la dirección para la primera vez y la marca; nada del alta.
        var comun = Leer(ComunJson);
        Assert.True(comun[CajaDeLaCuenta.EnUnaCuenta]!.GetValue<bool>());
        foreach (var clave in new[] { "CajaId", "LlaveProtegida", "LlavePorEstrenarProtegida", "LlaveDelServicio", "DireccionDeConfianza", "LlaveNueva", "YaHabloTls" })
            Assert.False(comun.ContainsKey(clave), clave);
        Assert.Equal(Servicio, comun["Servicio"]!.GetValue<string>());
        Assert.Equal(Impresora, comun["Impresora"]!.GetValue<string>());
        Assert.Equal("COM3", comun["Lector"]!["Puerto"]!.GetValue<string>());
        // Lo que lee la caja: todo junto, como antes.
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal(Impresora, leida.Configuracion["Impresora"]!.GetValue<string>());
        Assert.Equal("Cola de prueba", leida.Configuracion["ColaImpresion"]!.GetValue<string>());
        Assert.Equal("LLAVE-DEL-SERVICIO", leida.Configuracion["LlaveDelServicio"]!.GetValue<string>());
        Assert.True(leida.Configuracion["YaHabloTls"]!.GetValue<bool>());
        Assert.False(leida.Configuracion.ContainsKey(CajaDeLaCuenta.EnUnaCuenta));
        Assert.Contains(_registro, l => l.StartsWith("La caja pasó a esta cuenta de Windows", StringComparison.Ordinal));

        // La siguiente vez ya es suya: no se mueve nada.
        var propiaAntes = File.ReadAllBytes(PropiaJson());
        var comunAntes = File.ReadAllBytes(ComunJson);
        var otraVez = Caja().Leer();
        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, otraVez.Donde);
        Assert.Equal(CajaId, otraVez.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal(propiaAntes, File.ReadAllBytes(PropiaJson()));
        Assert.Equal(comunAntes, File.ReadAllBytes(ComunJson));
    }

    [Fact]
    public void Otra_cuenta_de_la_pc_no_tiene_su_llave_ni_su_copia_y_pide_su_alta()
    {
        EscribirLaComun(ConAlta());
        ConSuCopia("");
        Caja("venta").Leer();

        var otra = Caja("otra").Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, otra.Donde);
        Assert.Equal(Path.Combine(DeLaCuenta("otra"), CajaDeLaCuenta.BaseLocal), otra.BaseLocal);
        Assert.False(File.Exists(otra.BaseLocal));
        Assert.Null(otra.Configuracion["CajaId"]);
        Assert.Null(otra.Configuracion["LlaveProtegida"]);
        Assert.Null(otra.Configuracion["LlaveDelServicio"]);
        // Lo del instalador sí: es de la PC.
        Assert.Equal(Impresora, otra.Configuracion["Impresora"]!.GetValue<string>());
        Assert.Equal(Servicio, otra.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal(CajaDeLaCuenta.EsDeOtraCuenta, otra.Aviso);
        Assert.False(Directory.Exists(DeLaCuenta("otra")));
        // Y aunque copiara el caja.json de la otra cuenta, la llave no se le abre.
        Assert.Null(Abierta(Leer(PropiaJson("venta"))["LlaveProtegida"], "otra", deLaCuenta: true));
    }

    [Fact]
    public void Una_cuenta_administradora_no_se_la_queda_y_la_franja_dice_que_se_abra_desde_la_venta()
    {
        EscribirLaComun(ConAlta());
        ConSuCopia("");
        var antes = File.ReadAllBytes(ComunJson);

        var leida = Caja("dueno", administradora: true).Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Comun, leida.Donde);
        Assert.Equal(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal), leida.BaseLocal);
        Assert.Equal(CajaDeLaCuenta.AbrelaDesdeLaVenta, leida.Aviso);
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal(antes, File.ReadAllBytes(ComunJson));
        Assert.True(File.Exists(leida.BaseLocal));
        Assert.False(Directory.Exists(DeLaCuenta("dueno")));

        // Ya pasada a la cuenta de la venta, la administradora la ve como de otra cuenta.
        Caja("venta").Leer();
        var despues = Caja("dueno", administradora: true).Leer();
        Assert.Equal(CajaDeLaCuenta.EsDeOtraCuenta, despues.Aviso);
        Assert.Null(despues.Configuracion["CajaId"]);
    }

    [Fact]
    public void Si_la_copia_no_se_puede_pasar_todo_queda_como_estaba_y_se_intenta_la_proxima_vez()
    {
        EscribirLaComun(ConAlta());
        ConSuCopia("", "-wal");
        var antes = File.ReadAllBytes(ComunJson);
        // Algo en el perfil que no deja poner el diario de la copia (en Windows: la copia abierta en otra sesión).
        var estorbo = Path.Combine(DeLaCuenta("venta"), CajaDeLaCuenta.BaseLocal + "-wal");
        Directory.CreateDirectory(estorbo);

        var leida = Caja().Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Comun, leida.Donde);
        Assert.Equal(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal), leida.BaseLocal);
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal(antes, File.ReadAllBytes(ComunJson));
        Assert.Equal("copia", File.ReadAllText(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal)));
        Assert.Equal("copia-wal", File.ReadAllText(Path.Combine(Comun, CajaDeLaCuenta.BaseLocal + "-wal")));
        Assert.False(File.Exists(PropiaJson()));
        Assert.False(File.Exists(Path.Combine(DeLaCuenta("venta"), CajaDeLaCuenta.BaseLocal)));
        Assert.Contains(_registro, l => l.Contains("se intenta la próxima vez", StringComparison.Ordinal));

        // La siguiente vez, sin el estorbo, pasa.
        Directory.Delete(estorbo);
        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, Caja().Leer().Donde);
        Assert.Equal("copia-wal", File.ReadAllText(Path.Combine(DeLaCuenta("venta"), CajaDeLaCuenta.BaseLocal + "-wal")));
    }

    [Fact]
    public void Una_llave_que_ya_no_se_abre_no_se_pasa_y_la_caja_pide_su_alta()
    {
        var deOtraPc = ConAlta();
        deOtraPc["LlaveProtegida"] = Convert.ToBase64String("de otra PC"u8.ToArray());
        EscribirLaComun(deOtraPc);

        var leida = Caja().Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, leida.Donde);
        Assert.Null(leida.Configuracion["LlaveProtegida"]);
        Assert.False(Leer(ComunJson).ContainsKey("LlaveProtegida"));
    }

    [Fact]
    public void Si_en_la_comun_aparece_otra_vez_un_alta_se_quita_y_la_de_la_cuenta_se_queda()
    {
        Pasada();
        var propiaAntes = File.ReadAllBytes(PropiaJson());
        // Una cuenta administradora le dio otra alta en la común (la caja guarda la marca con ella).
        var otraAlta = ConAlta();
        otraAlta["CajaId"] = "5a1d4c3e-0000-4000-8000-000000000008";
        otraAlta[CajaDeLaCuenta.EnUnaCuenta] = true;
        EscribirLaComun(otraAlta);

        var leida = Caja().Leer();

        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal(propiaAntes, File.ReadAllBytes(PropiaJson()));
        var comun = Leer(ComunJson);
        Assert.False(comun.ContainsKey("CajaId"));
        Assert.False(comun.ContainsKey("LlaveProtegida"));
        Assert.True(comun[CajaDeLaCuenta.EnUnaCuenta]!.GetValue<bool>());
    }

    [Fact]
    public void En_una_pc_sin_instalar_se_parte_del_caja_json_del_programa_y_no_se_escribe_nada()
    {
        var delPrograma = Path.Combine(_carpeta.Ruta, "programa-caja.json");
        File.WriteAllText(delPrograma, """{ "Servicio": "http://localhost:5080", "CajaId": null, "Impresora": "" }""");

        var leida = Caja(porOmision: delPrograma).Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, leida.Donde);
        Assert.Equal("http://localhost:5080", leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Null(leida.Aviso);
        Assert.False(Directory.Exists(Comun));
        Assert.False(Directory.Exists(DeLaCuenta("venta")));
    }

    [Fact]
    public void Guardar_en_la_cuenta_solo_escribe_lo_del_alta_y_lo_del_instalador_se_queda_en_la_comun()
    {
        Pasada();
        var comunAntes = File.ReadAllBytes(ComunJson);
        var todo = Caja().Leer().Configuracion;
        todo["Impresora"] = "otra impresora";
        todo["LlaveDelServicio"] = "LA-QUE-APRENDIO";

        Caja().GuardarEnLaCuenta(todo);

        var propia = Leer(PropiaJson());
        Assert.All(propia, p => Assert.Contains(p.Key, CajaDeLaCuenta.DeLaCuenta));
        Assert.Equal("LA-QUE-APRENDIO", propia["LlaveDelServicio"]!.GetValue<string>());
        Assert.Equal(comunAntes, File.ReadAllBytes(ComunJson));
        Assert.Equal(Impresora, Caja().Leer().Configuracion["Impresora"]!.GetValue<string>());
        Assert.False(File.Exists(PropiaJson() + ".nuevo"));
    }

    // ── El cambio del instalador ──

    [Fact]
    public void El_cambio_del_instalador_se_toma_una_sola_vez()
    {
        Pasada();
        DejarElCambio("uno", Mudada, "LLAVE-DE-LA-PC-NUEVA", altaOtraVez: false);

        var leida = Caja().Leer();

        Assert.Equal(Mudada, leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal(Mudada, leida.Configuracion["DireccionDeConfianza"]!.GetValue<string>());
        Assert.Equal("LLAVE-DE-LA-PC-NUEVA", leida.Configuracion["LlaveDelServicio"]!.GetValue<string>());
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal("la-llave", Abierta(leida.Configuracion["LlaveProtegida"], "venta", deLaCuenta: true));
        Assert.Equal("uno", Leer(PropiaJson())[CajaDeLaCuenta.CambioTomado]!.GetValue<string>());
        Assert.Contains(_registro, l => l.StartsWith("La caja tomó el cambio del instalador", StringComparison.Ordinal));

        // Después la caja aprende otra dirección (la principal cambió de IP) y guarda sin decir el cambio tomado: no se le vuelve a poner.
        var aprendida = (JsonObject)leida.Configuracion.DeepClone();
        aprendida.Remove(CajaDeLaCuenta.CambioTomado);
        aprendida["Servicio"] = "http://192.0.2.51:5080/";
        Caja().GuardarEnLaCuenta(aprendida);

        Assert.Equal("http://192.0.2.51:5080/", Caja().Leer().Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal("uno", Leer(PropiaJson())[CajaDeLaCuenta.CambioTomado]!.GetValue<string>());
    }

    [Fact]
    public void Un_cambio_que_otra_cuenta_pudo_escribir_no_se_toma()
    {
        Pasada();
        _delAdministrador = false;
        DejarElCambio("uno", Mudada, "LLAVE-DE-OTRO", altaOtraVez: true);

        var leida = Caja().Leer();

        Assert.Equal(Servicio, leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal("LLAVE-DEL-SERVICIO", leida.Configuracion["LlaveDelServicio"]!.GetValue<string>());
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.False(Leer(PropiaJson()).ContainsKey(CajaDeLaCuenta.CambioTomado));
        Assert.Contains(_registro, l => l.StartsWith($"No se tomó {CajaDeLaCuenta.ArchivoDelCambio}", StringComparison.Ordinal));
    }

    [Fact]
    public void Con_alta_otra_vez_la_caja_la_pide_y_su_alta_nueva_no_se_la_vuelve_a_quitar()
    {
        Pasada();
        DejarElCambio("dos", Mudada, null, altaOtraVez: true);

        var leida = Caja().Leer();

        Assert.Equal(Mudada, leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Null(leida.Configuracion["CajaId"]);
        Assert.Null(leida.Configuracion["LlaveProtegida"]);
        Assert.Null(leida.Configuracion["LlavePorEstrenarProtegida"]);
        Assert.Null(leida.Configuracion["LlaveDelServicio"]);

        // La caja pide su alta y la guarda (lo que guarda la caja no trae el cambio tomado).
        var conAlta = (JsonObject)leida.Configuracion.DeepClone();
        conAlta.Remove(CajaDeLaCuenta.CambioTomado);
        conAlta["CajaId"] = "5a1d4c3e-0000-4000-8000-000000000009";
        conAlta["LlaveProtegida"] = Cifrada("la-nueva", "venta", deLaCuenta: true);
        Caja().GuardarEnLaCuenta(conAlta);

        var otraVez = Caja().Leer();
        Assert.Equal("5a1d4c3e-0000-4000-8000-000000000009", otraVez.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal("la-nueva", Abierta(otraVez.Configuracion["LlaveProtegida"], "venta", deLaCuenta: true));
    }

    [Fact]
    public void Una_cuenta_sin_alta_no_toma_el_cambio_y_el_alta_que_le_den_lo_da_por_tomado()
    {
        Pasada();
        DejarElCambio("tres", Mudada, "LLAVE-DE-LA-PC-NUEVA", altaOtraVez: true);

        var otra = Caja("otra").Leer();

        Assert.Equal(Servicio, otra.Configuracion["Servicio"]!.GetValue<string>());
        Assert.False(Directory.Exists(DeLaCuenta("otra")));

        // Se da de alta con la PC a la que ya le habla: el cambio de antes no es para esa alta.
        var conAlta = (JsonObject)otra.Configuracion.DeepClone();
        conAlta["CajaId"] = "5a1d4c3e-0000-4000-8000-00000000000a";
        conAlta["LlaveProtegida"] = Cifrada("la-de-otra", "otra", deLaCuenta: true);
        conAlta["LlaveDelServicio"] = "LA-QUE-APRENDIO";
        Caja("otra").GuardarEnLaCuenta(conAlta);

        Assert.Equal("tres", Leer(PropiaJson("otra"))[CajaDeLaCuenta.CambioTomado]!.GetValue<string>());
        var despues = Caja("otra").Leer();
        Assert.Equal("5a1d4c3e-0000-4000-8000-00000000000a", despues.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal("LA-QUE-APRENDIO", despues.Configuracion["LlaveDelServicio"]!.GetValue<string>());
        Assert.Null(despues.Aviso);
    }

    [Fact]
    public void Lo_que_el_instalador_dejo_antes_de_pasarla_no_se_vuelve_a_tomar()
    {
        // Ya está en la común (el instalador la convirtió ahí); el archivo es de una mudanza de antes.
        EscribirLaComun(ConAlta());
        DejarElCambio("viejo", "http://192.0.2.99:5080/", "OTRA-LLAVE", altaOtraVez: true);

        var leida = Caja().Leer();

        Assert.Equal(CajaDeLaCuenta.Donde.Cuenta, leida.Donde);
        Assert.Equal(Servicio, leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.Equal("viejo", Leer(PropiaJson())[CajaDeLaCuenta.CambioTomado]!.GetValue<string>());
    }

    [Theory]
    [InlineData("no es JSON")]
    [InlineData("""{ "Id": "", "Servicio": "http://192.0.2.50:5080/" }""")]
    [InlineData("""{ "Id": "uno" }""")]
    public void Un_cambio_que_no_se_entiende_no_se_toma(string contenido)
    {
        Pasada();
        Directory.CreateDirectory(DelInstalador);
        File.WriteAllText(Path.Combine(DelInstalador, CajaDeLaCuenta.ArchivoDelCambio), contenido);

        var leida = Caja().Leer();

        Assert.Equal(Servicio, leida.Configuracion["Servicio"]!.GetValue<string>());
        Assert.Equal(CajaId, leida.Configuracion["CajaId"]!.GetValue<string>());
        Assert.False(Leer(PropiaJson()).ContainsKey(CajaDeLaCuenta.CambioTomado));
    }

    [Fact]
    public void Una_llave_repetida_en_la_comun_toma_la_de_abajo_sin_tronar()
    {
        Pasada();
        File.WriteAllText(ComunJson, $$"""
            {
              "Servicio": "{{Servicio}}",
              "colasImpresion": [ { "Cola": "Cola 2", "Impresora": 2 } ],
              "EnUnaCuenta": true,
              "ColasImpresion": null
            }
            """);

        var deLaCuenta = Caja().Leer();
        var deAdmin = Caja(administradora: true).Leer();

        Assert.Null(deLaCuenta.Configuracion["ColasImpresion"]);
        Assert.Null(deAdmin.Configuracion["ColasImpresion"]);
    }
}
