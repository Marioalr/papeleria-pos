using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Nube;

namespace PapeleriaPos.Pruebas.Servicio.Nube;

/// <summary>
/// Auditoría 2, D8 (opción A, con el OK del dueño): una vez al día, la última copia del día sube cifrada a Google Drive; si se corta, sigue;
/// allá se guardan las de un mes y una por mes; si no sube, lo dicen las cajas. Contra un Google de mentiras (<see cref="GoogleDePrueba"/>).
/// </summary>
public sealed class RespaldoEnLaNubeTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-nube-").FullName;
    private readonly GoogleDePrueba _google = new();
    private readonly GuardaDePrueba _guarda = new();
    private readonly byte[] _secreto = CodigoDeRecuperacion.Nuevo();

    public void Dispose()
    {
        _google.Dispose();
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private string Base => Path.Combine(_carpeta, "pos.db");
    private string CarpetaRespaldos => Path.Combine(_carpeta, "respaldos");

    /// <summary>Un día cualquiera de la tienda, a esa hora de México.</summary>
    private static readonly DateOnly Hoy = new(2026, 12, 5);

    private static DateTime A(DateOnly dia, int hora, int minuto = 0) => HoraMexico.AUtc(dia.ToDateTime(new TimeOnly(hora, minuto)));

    private ServicioRespaldos Respaldos() =>
        new($"Data Source={Base};Pooling=False", CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { Activo = false };

    private RespaldoEnLaNube Nube(ServicioRespaldos respaldos, DateTime ahoraUtc, int maximoKBps = 0) =>
        new(respaldos, _guarda, _google.Cliente(), NullLogger.Instance) { AhoraUtc = () => ahoraUtc, MaximoKBps = maximoKBps };

    /// <summary>Conectada hace 10 días (o cuando se diga), sin sucursal (la carpeta de siempre) o con la de ejemplo que se diga.</summary>
    private void Conectar(string? carpeta = null, DateTime? conectadaUtc = null, string? sucursal = null) =>
        new ConexionDeLaNube("cliente", "secreto", _google.TokenDeRenovacion, _secreto, conectadaUtc ?? A(Hoy.AddDays(-10), 10), carpeta, sucursal)
            .Guardar(_carpeta, _guarda);

    /// <summary>Un respaldo en la carpeta, escrito a esa hora (como los deja el servicio: el nombre con su día).</summary>
    private string Respaldo(string nombre, DateTime escritoUtc, byte[]? contenido = null)
    {
        Directory.CreateDirectory(CarpetaRespaldos);
        var ruta = Path.Combine(CarpetaRespaldos, nombre);
        File.WriteAllBytes(ruta, contenido ?? System.Text.Encoding.UTF8.GetBytes($"la base de {nombre} " + new string('x', 5000)));
        File.SetLastWriteTimeUtc(ruta, escritoUtc);
        return ruta;
    }

    private byte[] Abrir(GoogleDePrueba.Archivo copia)
    {
        var cifrada = Path.Combine(_carpeta, "bajada-" + copia.Nombre);
        File.WriteAllBytes(cifrada, copia.Bytes);
        var abierta = Path.Combine(_carpeta, "abierta-" + Guid.NewGuid().ToString("N") + ".db");
        CopiaCifrada.Descifrar(cifrada, abierta, _secreto);
        return File.ReadAllBytes(abierta);
    }

    [Fact]
    public async Task Sube_cifrada_solo_la_ultima_copia_del_ultimo_dia_cerrado_una_vez_y_se_abre_con_el_codigo()
    {
        Conectar();
        var ayer = Hoy.AddDays(-1);
        Respaldo($"pos-{ayer:yyyy-MM-dd}.db", A(ayer, 9));
        Respaldo($"pos-{ayer:yyyy-MM-dd}-hora-1500.db", A(ayer, 15));
        var ultimaDeAyer = Respaldo($"pos-{ayer:yyyy-MM-dd}-z-2105.db", A(ayer, 21, 5));
        Respaldo($"pos-{Hoy:yyyy-MM-dd}.db", A(Hoy, 9));
        // Con la base dañada: las de rescate nunca suben.
        Directory.CreateDirectory(Path.Combine(CarpetaRespaldos, "rescate"));
        File.WriteAllText(Path.Combine(CarpetaRespaldos, "rescate", $"rescate-{Hoy:yyyy-MM-dd}-1100.db"), "rescate");
        var respaldos = Respaldos();

        // A mediodía: hoy no ha cerrado, sube la de ayer (la última de ayer, el corte Z).
        await Nube(respaldos, A(Hoy, 12)).SiTocaAsync(default);

        var copia = Assert.Single(_google.Copias);
        Assert.Equal($"pos-{ayer:yyyy-MM-dd}.db.cifrado", copia.Nombre);
        Assert.Equal(_google.Carpeta!.Id, copia.Padre);
        Assert.Equal(File.ReadAllBytes(ultimaDeAyer), Abrir(copia));
        Assert.DoesNotContain("la base de", System.Text.Encoding.UTF8.GetString(copia.Bytes));
        var estado = EstadoDeLaNube.Leer(_carpeta);
        Assert.Equal(ayer, estado.UltimoDia);
        Assert.Null(estado.AMedias);
        Assert.Empty(Directory.GetFiles(Path.Combine(CarpetaRespaldos, RespaldoEnLaNube.CarpetaDeTrabajo)));
        // La carpeta de Drive se creó una vez y se recuerda.
        Assert.Equal(_google.Carpeta.Id, ConexionDeLaNube.Leer(_carpeta, _guarda)!.Carpeta);

        // Una hora después: nada nuevo que subir.
        await Nube(respaldos, A(Hoy, 13)).SiTocaAsync(default);
        Assert.Single(_google.Copias);

        // En la noche, dos horas después del cierre (21:00 de fábrica): la de hoy.
        var ultimaDeHoy = Respaldo($"pos-{Hoy:yyyy-MM-dd}-hora-2100.db", A(Hoy, 21, 1));
        await Nube(respaldos, A(Hoy, 22, 30)).SiTocaAsync(default);
        Assert.Single(_google.Copias);
        await Nube(respaldos, A(Hoy, 23, 5)).SiTocaAsync(default);
        var deHoy = Assert.Single(_google.Copias, c => c.Nombre == $"pos-{Hoy:yyyy-MM-dd}.db.cifrado");
        Assert.Equal(File.ReadAllBytes(ultimaDeHoy), Abrir(deHoy));
        Assert.Null(respaldos.AvisoSegunda);
    }

    [Fact]
    public async Task Si_se_juntan_dias_sin_subir_solo_sube_la_mas_reciente()
    {
        Conectar();
        for (var dia = 1; dia <= 4; dia++)
            Respaldo($"pos-{Hoy.AddDays(-dia):yyyy-MM-dd}.db", A(Hoy.AddDays(-dia), 20));

        await Nube(Respaldos(), A(Hoy, 10)).SiTocaAsync(default);

        Assert.Equal([$"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db.cifrado"], _google.Copias.Select(c => c.Nombre));
    }

    /// <summary>Más de un pedazo (8 MiB) que no se comprime: se corta tras el primero y la siguiente vuelta sigue desde ahí, con la misma copia cifrada.</summary>
    [Fact]
    public async Task Si_se_corta_la_subida_la_siguiente_vuelta_sigue_desde_donde_se_quedo()
    {
        Conectar(conectadaUtc: A(Hoy.AddDays(-1), 10));
        var ayer = Hoy.AddDays(-1);
        var grande = Respaldo($"pos-{ayer:yyyy-MM-dd}.db", A(ayer, 20), System.Security.Cryptography.RandomNumberGenerator.GetBytes(11 * 1024 * 1024));
        _google.CortarDespuesDePedazos = 1;
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);

        Assert.Empty(_google.Copias);
        var aMedias = EstadoDeLaNube.Leer(_carpeta).AMedias;
        Assert.NotNull(aMedias);
        Assert.Equal(ClienteDeGoogle.Pedazo, _google.BytesSubidos);
        var cifrada = File.ReadAllBytes(aMedias.Cifrada);
        // Recién cortado no avisa: se conectó ayer y es la primera subida.
        Assert.Null(respaldos.AvisoSegunda);

        await Nube(respaldos, A(Hoy, 10, 15)).SiTocaAsync(default);

        var copia = Assert.Single(_google.Copias);
        Assert.Equal(cifrada, copia.Bytes);
        Assert.Equal(cifrada.Length, _google.BytesSubidos);
        Assert.Contains("PUT /sesion/", string.Join("\n", _google.Pedidos));
        Assert.Equal(File.ReadAllBytes(grande), Abrir(copia));
        Assert.Null(EstadoDeLaNube.Leer(_carpeta).AMedias);
    }

    [Fact]
    public async Task Alla_se_quedan_las_de_un_mes_una_por_mes_de_un_anio_y_lo_ajeno_no_se_toca()
    {
        var carpeta = _google.PonerCarpeta();
        Conectar(carpeta.Id);
        // 400 días de copias diarias, una repetida (subida dos veces) y un archivo que no es una copia.
        for (var dia = 2; dia <= 400; dia++)
            _google.Poner(RespaldoEnLaNube.NombreEnLaNube(Hoy.AddDays(-dia)), carpeta.Id, A(Hoy.AddDays(-dia), 22));
        var vieja = _google.Poner(RespaldoEnLaNube.NombreEnLaNube(Hoy.AddDays(-3)), carpeta.Id, A(Hoy.AddDays(-3), 21));
        var ajeno = _google.Poner("notas.txt", carpeta.Id);
        Respaldo($"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db", A(Hoy.AddDays(-1), 20));

        await Nube(Respaldos(), A(Hoy, 10)).SiTocaAsync(default);

        var dias = _google.Copias.Where(c => c.Nombre != "notas.txt")
            .Select(c => DateOnly.ParseExact(c.Nombre[4..14], "yyyy-MM-dd", CultureInfo.InvariantCulture)).Order().ToList();
        Assert.Equal(dias.Distinct().Count(), dias.Count);
        Assert.DoesNotContain(vieja.Id, _google.Archivos.Keys);
        Assert.Contains(ajeno.Id, _google.Archivos.Keys);
        var recientes = dias.Where(d => d > Hoy.AddDays(-30)).ToList();
        Assert.Equal(Enumerable.Range(1, 29).Select(i => Hoy.AddDays(-i)).Order(), recientes);
        var mensuales = dias.Where(d => d <= Hoy.AddDays(-30)).ToList();
        Assert.All(mensuales, d => Assert.True(d.Day == 1 || d == Hoy.AddDays(-400), $"{d} no es la primera de su mes"));
        Assert.True(mensuales.Count is >= 11 and <= 13, string.Join(", ", mensuales));
        Assert.True(mensuales.Min() >= new DateOnly(Hoy.Year, Hoy.Month, 1).AddMonths(-12), string.Join(", ", mensuales));
    }

    [Fact]
    public async Task Si_Google_ya_no_deja_subir_lo_dicen_las_cajas_hasta_que_se_vuelve_a_conectar()
    {
        Conectar();
        Respaldo($"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db", A(Hoy.AddDays(-1), 20));
        _google.ErrorAlRenovar = "invalid_grant";
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);

        Assert.Empty(_google.Copias);
        Assert.Contains("volver a conectarla", respaldos.AvisoSegunda);
        Assert.True(EstadoDeLaNube.Leer(_carpeta).SinPermiso);

        // Ya conectada otra vez (nube-conectar quita la marca): sube y deja de avisar.
        _google.ErrorAlRenovar = null;
        (EstadoDeLaNube.Leer(_carpeta) with { SinPermiso = false }).Guardar(_carpeta);
        await Nube(respaldos, A(Hoy, 10, 15)).SiTocaAsync(default);
        Assert.Single(_google.Copias);
        Assert.Null(respaldos.AvisoSegunda);
    }

    /// <summary>
    /// Revisión del #359, C1: con un respaldo cada día, la copia que espera siempre es de ayer. «No sube desde…» se cuenta desde la última subida
    /// buena: sin internet, avisa desde el tercer día (Nube:AvisarALosDias, 3 de fábrica), aunque cada día haya una copia nueva.
    /// </summary>
    [Fact]
    public async Task Sin_internet_con_un_respaldo_cada_dia_avisa_desde_el_tercer_dia_sin_subir()
    {
        Conectar();
        var respaldos = Respaldos();
        var primero = Hoy.AddDays(-4);
        Respaldo($"pos-{primero.AddDays(-1):yyyy-MM-dd}.db", A(primero.AddDays(-1), 20));
        await Nube(respaldos, A(primero, 10)).SiTocaAsync(default);
        Assert.Single(_google.Copias);
        _google.SinInternet = true;

        var avisos = new List<string?>();
        for (var dias = 1; dias <= 4; dias++)
        {
            var dia = primero.AddDays(dias);
            Respaldo($"pos-{dia.AddDays(-1):yyyy-MM-dd}.db", A(dia.AddDays(-1), 20));
            await Nube(respaldos, A(dia, 10)).SiTocaAsync(default);
            avisos.Add(respaldos.AvisoSegunda);
        }

        Assert.Null(avisos[0]);
        Assert.Null(avisos[1]);
        var desde = primero.ToString("dd/MM", CultureInfo.InvariantCulture);
        Assert.StartsWith($"La copia a la nube no sube desde el {desde}", avisos[2]);
        Assert.StartsWith($"La copia a la nube no sube desde el {desde}", avisos[3]);

        // Vuelve el internet: sube la más reciente y deja de avisar.
        _google.SinInternet = false;
        await Nube(respaldos, A(Hoy, 10, 15)).SiTocaAsync(default);
        Assert.Contains(_google.Copias, c => c.Nombre == $"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db.cifrado");
        Assert.Null(respaldos.AvisoSegunda);
    }

    /// <summary>
    /// Revisión del #359, C1: recién conectada, con copias viejas por subir (la tienda cerró unos días) y sin internet, no avisa: nunca hubo
    /// subida, y se cuenta desde la conexión. Si sigue sin subir, avisa al tercer día de conectada.
    /// </summary>
    [Fact]
    public async Task Recien_conectada_con_copias_viejas_por_subir_no_avisa_hasta_que_pasan_los_dias()
    {
        Conectar(conectadaUtc: A(Hoy, 9));
        _google.SinInternet = true;
        Respaldo($"pos-{Hoy.AddDays(-6):yyyy-MM-dd}.db", A(Hoy.AddDays(-6), 20));
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);
        Assert.Null(respaldos.AvisoSegunda);
        await Nube(respaldos, A(Hoy.AddDays(2), 10)).SiTocaAsync(default);
        Assert.Null(respaldos.AvisoSegunda);

        await Nube(respaldos, A(Hoy.AddDays(3), 10)).SiTocaAsync(default);
        Assert.StartsWith($"La copia a la nube no sube desde el {Hoy.ToString("dd/MM", CultureInfo.InvariantCulture)}", respaldos.AvisoSegunda);
    }

    /// <summary>Revisión del #359, C1: el aviso se calcula pase lo que pase en la vuelta, también con un error que no se esperaba.</summary>
    [Fact]
    public async Task Con_un_error_que_no_se_esperaba_el_aviso_se_calcula_igual()
    {
        Conectar();
        Respaldo($"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db", A(Hoy.AddDays(-1), 20));
        _google.Tronar = new InvalidOperationException("Algo que no se esperaba (prueba).");
        var respaldos = Respaldos();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default));

        Assert.StartsWith("La copia a la nube no sube desde el", respaldos.AvisoSegunda);
    }

    /// <summary>
    /// Revisión del #359, C2: con el reloj de la PC un año adelantado sube una copia «del futuro». Al corregir el reloj, nada era más nuevo y
    /// ya no subía nada, sin avisar. Ahora sube la del último día cerrado, una sola vez, y luego sigue como siempre.
    /// </summary>
    [Fact]
    public async Task Con_el_reloj_adelantado_un_anio_y_luego_corregido_vuelve_a_subir_una_vez_por_dia()
    {
        Conectar();
        var respaldos = Respaldos();
        var futuro = Hoy.AddYears(1);
        Respaldo($"pos-{futuro.AddDays(-1):yyyy-MM-dd}.db", A(futuro.AddDays(-1), 20));
        await Nube(respaldos, A(futuro, 10)).SiTocaAsync(default);
        Assert.Equal(futuro.AddDays(-1), EstadoDeLaNube.Leer(_carpeta).UltimoDia);

        // Ya con el reloj bien.
        Respaldo($"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db", A(Hoy.AddDays(-1), 20));
        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);
        await Nube(respaldos, A(Hoy, 10, 15)).SiTocaAsync(default);

        Assert.Single(_google.Copias, c => c.Nombre == $"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db.cifrado");
        Assert.Equal(Hoy.AddDays(-1), EstadoDeLaNube.Leer(_carpeta).UltimoDia);
        Assert.Null(respaldos.AvisoSegunda);
        Respaldo($"pos-{Hoy:yyyy-MM-dd}.db", A(Hoy, 20));
        await Nube(respaldos, A(Hoy.AddDays(1), 10)).SiTocaAsync(default);
        await Nube(respaldos, A(Hoy.AddDays(1), 10, 15)).SiTocaAsync(default);
        Assert.Single(_google.Copias, c => c.Nombre == $"pos-{Hoy:yyyy-MM-dd}.db.cifrado");
        Assert.Equal(3, _google.Copias.Count());
    }

    /// <summary>
    /// Revisión del #359, C4: el token de acceso dura una hora; si Drive contesta 401 a media subida, no es «sin permiso»: se pide otro, se
    /// pregunta cuánto llegó y la subida sigue en la misma vuelta.
    /// </summary>
    [Fact]
    public async Task Un_401_de_drive_a_media_subida_pide_otro_token_y_sigue()
    {
        Conectar();
        var ayer = Hoy.AddDays(-1);
        var grande = Respaldo($"pos-{ayer:yyyy-MM-dd}.db", A(ayer, 20), System.Security.Cryptography.RandomNumberGenerator.GetBytes(11 * 1024 * 1024));
        _google.VencerDespuesDePedazos = 1;
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);

        var copia = Assert.Single(_google.Copias);
        Assert.Equal(File.ReadAllBytes(grande), Abrir(copia));
        var estado = EstadoDeLaNube.Leer(_carpeta);
        Assert.False(estado.SinPermiso);
        Assert.Null(estado.AMedias);
        Assert.Equal(ayer, estado.UltimoDia);
        Assert.Null(respaldos.AvisoSegunda);
        // El de la vuelta, el de después del 401 y el de limpiar lo viejo.
        Assert.Equal(3, _google.Renovaciones);
    }

    /// <summary>Revisión del #359, C5: con dos cajas principales en la misma cuenta, cada sucursal sube a su carpeta, con su nombre.</summary>
    [Fact]
    public async Task La_carpeta_de_drive_lleva_el_nombre_de_la_sucursal()
    {
        Conectar(sucursal: "Sucursal 2");
        Respaldo($"pos-{Hoy.AddDays(-1):yyyy-MM-dd}.db", A(Hoy.AddDays(-1), 20));

        await Nube(Respaldos(), A(Hoy, 10)).SiTocaAsync(default);

        Assert.Equal("Respaldos PapeleriaPos - Sucursal 2", _google.Carpeta!.Nombre);
        Assert.Equal(_google.Carpeta.Id, Assert.Single(_google.Copias).Padre);
        Assert.Equal("Sucursal 2", ConexionDeLaNube.Leer(_carpeta, _guarda)!.Sucursal);
    }

    /// <summary>Revisión del #359, N2: con el freno, pedazos de 1 MiB (no de 8): el freno espera entre pedazos.</summary>
    [Fact]
    public async Task Con_el_freno_sube_en_pedazos_de_un_mega()
    {
        Conectar();
        var ayer = Hoy.AddDays(-1);
        Respaldo($"pos-{ayer:yyyy-MM-dd}.db", A(ayer, 20), System.Security.Cryptography.RandomNumberGenerator.GetBytes(3 * 1024 * 1024));

        await Nube(Respaldos(), A(Hoy, 10), maximoKBps: 1_000_000).SiTocaAsync(default);

        Assert.Single(_google.Copias);
        Assert.True(_google.Pedazos.Count >= 3, string.Join(", ", _google.Pedazos));
        Assert.All(_google.Pedazos, p => Assert.True(p <= ClienteDeGoogle.PedazoConFreno, $"{p}"));
    }

    [Fact]
    public async Task Sin_conectar_no_hace_nada_ni_avisa()
    {
        Respaldo($"pos-{Hoy.AddDays(-5):yyyy-MM-dd}.db", A(Hoy.AddDays(-5), 20));
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);

        Assert.Empty(_google.Pedidos);
        Assert.Null(respaldos.AvisoSegunda);
        Assert.False(File.Exists(Path.Combine(_carpeta, EstadoDeLaNube.Archivo)));
    }

    [Fact]
    public async Task Una_conexion_que_no_se_puede_abrir_en_esta_pc_lo_dicen_las_cajas()
    {
        Conectar();
        var archivo = Path.Combine(_carpeta, ConexionDeLaNube.Archivo);
        File.WriteAllText(archivo, File.ReadAllText(archivo).Replace("\"Protegido\": \"UF", "\"Protegido\": \"QU", StringComparison.Ordinal));
        var respaldos = Respaldos();

        await Nube(respaldos, A(Hoy, 10)).SiTocaAsync(default);

        Assert.Empty(_google.Pedidos);
        Assert.Contains("volver a conectarla", respaldos.AvisoSegunda);
    }

    [Fact]
    public void El_archivo_de_la_conexion_no_deja_leer_el_token_ni_los_secretos()
    {
        Conectar();

        var texto = File.ReadAllText(Path.Combine(_carpeta, ConexionDeLaNube.Archivo));

        Assert.DoesNotContain(_google.TokenDeRenovacion, texto);
        Assert.DoesNotContain("secreto", texto);
        Assert.DoesNotContain(Convert.ToBase64String(_secreto), texto);
        var leida = ConexionDeLaNube.Leer(_carpeta, _guarda)!;
        Assert.Equal((_google.TokenDeRenovacion, "secreto"), (leida.TokenDeRenovacion, leida.Secreto));
        Assert.Equal(_secreto, leida.SecretoDelCodigo);
    }

    /// <summary>En Windows, DPAPI de verdad (con el alcance de la máquina): lo que se protege se recupera, y no queda legible.</summary>
    [Fact]
    public void En_windows_dpapi_protege_y_recupera()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var guarda = new DpapiDeLaMaquina();
        var datos = System.Text.Encoding.UTF8.GetBytes("un token de prueba");

        var protegidos = guarda.Proteger(datos);

        Assert.DoesNotContain("token", System.Text.Encoding.UTF8.GetString(protegidos));
        Assert.Equal(datos, guarda.Desproteger(protegidos));
    }
}
