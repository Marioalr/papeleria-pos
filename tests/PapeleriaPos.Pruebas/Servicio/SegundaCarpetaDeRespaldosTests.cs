using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Auditoría 2, A12-04: los respaldos estaban en el mismo disco que la base. Una segunda carpeta (Respaldos:SegundaCarpeta; dónde, lo
/// decide el dueño) recibe cada respaldo en cuanto sale, y la franja avisa si no se pudo copiar. Con la primera revisión del #326 (B1 a B9).
/// </summary>
public sealed class SegundaCarpetaDeRespaldosTests : IDisposable
{
    private readonly string _carpeta = Directory.CreateTempSubdirectory("pos-segunda-carpeta-").FullName;

    private string Ruta => Path.Combine(_carpeta, "pos.db");
    private string Cadena => $"Data Source={Ruta};Pooling=False";
    private string CarpetaRespaldos => Path.Combine(_carpeta, "respaldos");
    private string Segunda => Path.Combine(_carpeta, "usb", "respaldos-pos");

    public void Dispose() => ArchivosDePrueba.BorrarCarpeta(_carpeta);

    private static readonly TimeSpan Plazo = TimeSpan.FromSeconds(30);

    /// <summary>Lo libre en el disco; con <paramref name="soloEn"/>, solo en esa carpeta (en las demás, no se sabe).</summary>
    private sealed class DiscoCon(long? libres, string? soloEn = null) : IEspacioEnDisco
    {
        public long? Libre(string carpeta) => soloEn is null || carpeta.StartsWith(soloEn, StringComparison.Ordinal) ? libres : null;
    }

    private void CrearBase(string? ruta = null)
    {
        using var conexion = new SqliteConnection($"Data Source={ruta ?? Ruta};Pooling=False");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "CREATE TABLE Ventas (Id INTEGER PRIMARY KEY, Total REAL); INSERT INTO Ventas (Total) VALUES (12.5)";
        comando.ExecuteNonQuery();
    }

    private OpcionesRespaldos Opciones(string? segunda, long? tope = null) =>
        new(segunda, tope ?? Respaldos.TopePorOmision, tope ?? Respaldos.TopePorOmision);

    private ServicioRespaldos Servicio(string? segunda, IEspacioEnDisco? disco = null, RevisionAlArrancar? revision = null) =>
        new(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { Opciones = Opciones(segunda), Disco = disco, Revision = revision };

    /// <summary>Donde quedan las copias de esta caja principal en la segunda carpeta.</summary>
    private static string Suya(ServicioRespaldos respaldos, string segunda) => Path.Combine(segunda, respaldos.Subcarpeta());

    private static async Task<T> EsperarAsync<T>(Func<Task<T?>> leer) where T : class
    {
        var hasta = DateTime.UtcNow + Plazo;
        while (true)
        {
            if (await leer() is { } listo)
                return listo;
            Assert.True(DateTime.UtcNow < hasta, "No llegó a tiempo.");
            await Task.Delay(100);
        }
    }

    private static IConfiguration Configuracion(params (string Clave, string Valor)[] valores) =>
        new ConfigurationBuilder().AddInMemoryCollection(valores.Select(v => new KeyValuePair<string, string?>(v.Clave, v.Valor))).Build();

    /// <summary>El servicio completo, con la segunda carpeta en servicio.json: al arrancar hace el del día y lo copia allá. Antes no había.</summary>
    [Fact]
    public async Task Con_segunda_carpeta_el_respaldo_del_dia_tambien_queda_alla()
    {
        Directory.CreateDirectory(Segunda);
        await using var servicio = await ServicioDePrueba.CrearEnCarpetaAsync(_carpeta, null, ("Respaldos:Activo", "true"),
            ("Respaldos:SegundaCarpeta", Segunda));
        // El servicio arranca con el primer cliente.
        var http = servicio.Fabrica.CreateClient();

        var copia = await EsperarAsync(() => Task.FromResult(Directory.GetFiles(Segunda, "pos-*.db", SearchOption.AllDirectories).SingleOrDefault()));

        var original = Path.Combine(_carpeta, "respaldos", Path.GetFileName(copia));
        Assert.Equal(File.ReadAllBytes(original), File.ReadAllBytes(copia));
        // En la subcarpeta de esta caja principal.
        Assert.NotEqual(Segunda, Path.GetDirectoryName(copia));
        Assert.Empty(Directory.GetFiles(Segunda, "*.tmp", SearchOption.AllDirectories));
        var estado = await http.GetFromJsonAsync<EstadoServicioDto>("api/estado");
        Assert.Null(estado!.AvisoRespaldos);
    }

    /// <summary>
    /// Si no está la segunda carpeta (la USB no está conectada), no se crea y la franja de las cajas lo dice. Revisión del #326 (B2): antes
    /// se creaba donde cayera la ruta, también en la USB de un cliente que tomara esa letra.
    /// </summary>
    [Fact]
    public async Task Si_no_esta_la_segunda_carpeta_no_se_crea_y_la_franja_lo_dice()
    {
        await using var servicio = await ServicioDePrueba.CrearEnCarpetaAsync(_carpeta, null, ("Respaldos:Activo", "true"),
            ("Respaldos:SegundaCarpeta", Segunda));
        var http = servicio.Fabrica.CreateClient();

        var aviso = await EsperarAsync(async () => (await http.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!.AvisoRespaldos);

        Assert.StartsWith("No se pudo copiar el respaldo a la segunda carpeta: avisa al dueño.", aviso);
        Assert.False(Directory.Exists(Segunda));
        Assert.False(Directory.Exists(Path.GetDirectoryName(Segunda)));
        // El respaldo de aquí sí salió.
        Assert.Single(Directory.GetFiles(CarpetaRespaldos, "pos-*.db"));
    }

    /// <summary>Revisión del #326 (B3): el respaldo del corte Z sale a la segunda carpeta enseguida, sin esperar a la siguiente hora.</summary>
    [Fact]
    public async Task El_respaldo_del_corte_sale_enseguida_a_la_segunda_carpeta()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda);

        respaldos.Hacer("z-2100");

        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        var copia = await EsperarAsync(() => Task.FromResult(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho)))
            ? Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho)) : null));
        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
    }

    [Fact]
    public async Task La_copia_lleva_el_mismo_nombre_y_la_misma_hora_y_no_se_repite()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var registro = new RegistroDePrueba<ServicioRespaldos>();
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, registro);
        respaldos.Hacer("z-2100");
        respaldos.Opciones = Opciones(Segunda);
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));

        await respaldos.SegundaCopiaSiFalta();

        var copia = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho));
        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
        Assert.Equal(File.GetLastWriteTimeUtc(hecho), File.GetLastWriteTimeUtc(copia));
        Assert.Null(respaldos.AvisoSegunda);
        Assert.Null(respaldos.Fallo);

        // Ya está: la siguiente hora no la vuelve a copiar.
        await respaldos.SegundaCopiaSiFalta();
        Assert.Single(registro.De(LogLevel.Information), m => m.StartsWith("Copia del respaldo en la segunda carpeta", StringComparison.Ordinal));
    }

    /// <summary>
    /// Revisión del #326 (B6): «ya la tiene» era el mismo nombre y el mismo largo. Uno ajeno o dañado del mismo largo se aceptaba para
    /// siempre. Ahora también la hora, y lo copiado se lee de vuelta.
    /// </summary>
    [Fact]
    public async Task Uno_viejo_del_mismo_largo_en_la_segunda_carpeta_se_vuelve_a_copiar()
    {
        CrearBase();
        var respaldos = Servicio(null);
        respaldos.Hacer("z-2100");
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        respaldos.Opciones = Opciones(Segunda);
        Directory.CreateDirectory(Suya(respaldos, Segunda));
        var copia = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho));
        File.WriteAllBytes(copia, new byte[new FileInfo(hecho).Length]);
        File.SetLastWriteTimeUtc(copia, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        await respaldos.SegundaCopiaSiFalta();

        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
        Assert.Null(respaldos.AvisoSegunda);
    }

    [Fact]
    public async Task El_aviso_se_va_cuando_la_copia_sale_y_dice_cual_es_la_ultima_que_tiene()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda);
        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();
        // Se quitó la USB.
        Directory.Delete(Path.GetDirectoryName(Segunda)!, recursive: true);
        respaldos.Hacer("ahora-2130");
        await respaldos.SegundaCopiaSiFalta();

        Assert.StartsWith("No se pudo copiar el respaldo a la segunda carpeta: avisa al dueño. No se encuentra la carpeta.", respaldos.AvisoSegunda);
        Assert.Contains($"No se pudo copiar el respaldo a la segunda carpeta {Segunda}", respaldos.Fallo);
        // La de aquí salió: la franja de arriba no dice nada de la de aquí.
        Assert.Null(respaldos.Aviso);

        // Volvió la USB.
        Directory.CreateDirectory(Segunda);
        await respaldos.SegundaCopiaSiFalta();

        Assert.Null(respaldos.AvisoSegunda);
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(Respaldos.Ultima(CarpetaRespaldos)!))));
    }

    /// <summary>Revisión del #326 (B9): si no cabe en la segunda carpeta, no se empieza la copia y se dice; no queda nada a medias.</summary>
    [Fact]
    public async Task Si_no_cabe_en_la_segunda_carpeta_no_queda_nada_a_medias_y_se_dice()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda, new DiscoCon(10, Segunda));
        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();

        Assert.StartsWith("No se pudo copiar el respaldo a la segunda carpeta", respaldos.AvisoSegunda);
        Assert.Contains("no cabe", respaldos.Fallo);
        Assert.Empty(Directory.GetFiles(Segunda, "*", SearchOption.AllDirectories));
    }

    /// <summary>Revisión del #326 (B9): una falla a media copia no deja el temporal ni la copia con el nombre bueno.</summary>
    [Fact]
    public async Task Una_falla_a_media_copia_no_deja_nada_a_medias()
    {
        CrearBase();
        var respaldos = Servicio(null);
        respaldos.Hacer("z-2100");
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        respaldos.Opciones = Opciones(Segunda);
        // Donde iría el temporal hay una carpeta: no se puede escribir.
        var destino = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho));
        Directory.CreateDirectory(destino + ".tmp");

        await respaldos.SegundaCopiaSiFalta();

        Assert.NotNull(respaldos.AvisoSegunda);
        Assert.False(File.Exists(destino));
    }

    /// <summary>
    /// Revisión del #326 (B1): el dueño eligió la misma nube para las dos tiendas. Con los mismos nombres, una se llevaba los respaldos de
    /// la otra. Cada caja principal escribe en su subcarpeta, y su limpieza no toca la de la otra.
    /// </summary>
    [Fact]
    public async Task Dos_cajas_principales_con_la_misma_segunda_carpeta_no_se_tocan()
    {
        Directory.CreateDirectory(Segunda);
        var una = await CajaPrincipalAsync("una", "Norte");
        var otra = await CajaPrincipalAsync("otra", "Sur");
        // Las de la otra, viejas: con la limpieza de la una se irían.
        Directory.CreateDirectory(Suya(otra, Segunda));
        foreach (var dia in Enumerable.Range(1, 9))
            File.WriteAllText(Path.Combine(Suya(otra, Segunda), $"pos-2020-01-0{dia}.db"), "de la otra tienda");

        una.Hacer("z-2100");
        await una.SegundaCopiaSiFalta();
        otra.Hacer("z-2100");
        await otra.SegundaCopiaSiFalta();

        Assert.NotEqual(una.Subcarpeta(), otra.Subcarpeta());
        Assert.StartsWith("Norte-", una.Subcarpeta());
        Assert.Single(Directory.GetFiles(Suya(una, Segunda)));
        // La de la otra se limpió con su propia limpieza (quedan las cinco más recientes), no con la de la una.
        Assert.Equal(5, Directory.GetFiles(Suya(otra, Segunda)).Length);
        Assert.Contains(Directory.GetFiles(Suya(otra, Segunda)), a => File.ReadAllBytes(a).Length > 100);
    }

    private async Task<ServicioRespaldos> CajaPrincipalAsync(string carpeta, string sucursal)
    {
        var ruta = Path.Combine(_carpeta, carpeta, "pos.db");
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        var cadena = $"Data Source={ruta};Pooling=False";
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadena)))
        {
            await BaseDeDatos.PrepararAsync(db);
            db.Sucursales.Add(new Sucursal { Clave = sucursal[..1], Nombre = sucursal });
            await db.SaveChangesAsync();
        }
        return new ServicioRespaldos(cadena, Path.Combine(_carpeta, carpeta, "respaldos"), 30, NullLogger<ServicioRespaldos>.Instance) { Opciones = Opciones(Segunda) };
    }

    /// <summary>
    /// Revisión del #326 (B5): con el reloj adelantado una vez, quedaba un respaldo «del futuro» como el más reciente por meses, y la segunda
    /// carpeta se quedaba con ese, sin aviso. Ahora va el último que se hizo.
    /// </summary>
    [Fact]
    public async Task Un_respaldo_del_futuro_no_detiene_la_copia_de_los_nuevos()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda);
        var delFuturo = Respaldos.Hacer(Cadena, CarpetaRespaldos, new DateTime(2027, 12, 31, 21, 0, 0), "z-2100");
        File.SetLastWriteTimeUtc(delFuturo, new DateTime(2027, 12, 31, 21, 0, 0, DateTimeKind.Utc));
        await respaldos.SegundaCopiaSiFalta();
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(delFuturo))));

        respaldos.Hacer("z-2130");
        await respaldos.SegundaCopiaSiFalta();

        var nuevo = Directory.GetFiles(CarpetaRespaldos).Single(a => a != delFuturo);
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(nuevo))));
    }

    /// <summary>
    /// Revisión del #326 (B3): con la base dañada al arrancar no se hacen respaldos, pero el de antes del apagón también debe salir del
    /// disco sospechoso. Antes la copia a la segunda carpeta se saltaba entera.
    /// </summary>
    [Fact]
    public async Task Con_la_base_danada_lleva_el_respaldo_de_antes_del_apagon()
    {
        CrearBase();
        var antes = Respaldos.Hacer(Cadena, CarpetaRespaldos, HoraMexico.ALocal(DateTime.UtcNow).AddHours(-1), "z-2100");
        Directory.CreateDirectory(Segunda);
        // Arrancó y se fue la luz; al volver, la base no pasó la revisión.
        new RevisionAlArrancar(Cadena, CarpetaRespaldos, new RevisionRapidaSqlite(), new RegistroDePrueba<RevisionAlArrancar>()).Revisar();
        var danada = new RevisionAlArrancar(Cadena, CarpetaRespaldos, new RevisionDanada(), new RegistroDePrueba<RevisionAlArrancar>());
        danada.Revisar();
        Assert.True(danada.BaseDanada);
        var respaldos = Servicio(Segunda, revision: danada);

        respaldos.Hacer();
        await respaldos.SegundaCopiaSiFalta();

        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(antes))));
    }

    /// <summary>Revisión del #326 (B8): mientras la franja dice «No se borra ningún respaldo», tampoco se poda la segunda carpeta.</summary>
    [Fact]
    public async Task Si_la_copia_no_pasa_la_revision_tampoco_se_poda_la_segunda_carpeta()
    {
        using (var conexion = new SqliteConnection(Cadena))
        {
            conexion.Open();
            using var comando = conexion.CreateCommand();
            comando.CommandText = """
                CREATE TABLE Ventas (Id INTEGER PRIMARY KEY, Detalle TEXT NOT NULL);
                WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2000)
                INSERT INTO Ventas (Detalle) SELECT printf('Venta %d con su detalle para llenar varias páginas de la base', i) FROM n;
                """;
            comando.ExecuteNonQuery();
        }
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda);
        Directory.CreateDirectory(Suya(respaldos, Segunda));
        foreach (var dia in Enumerable.Range(1, 9))
            File.WriteAllText(Path.Combine(Suya(respaldos, Segunda), $"pos-2020-01-0{dia}.db"), "vieja");
        var bueno = Respaldos.Hacer(Cadena, CarpetaRespaldos, HoraMexico.ALocal(DateTime.UtcNow).AddHours(-1), "z-2100");
        // Un sector malo del disco: la copia de hoy no pasa la revisión.
        using (var archivo = new FileStream(Ruta, FileMode.Open, FileAccess.Write))
        {
            archivo.Position = 4096 * 5;
            archivo.Write(new byte[4096 * 3]);
        }

        respaldos.Hacer();
        await respaldos.SegundaCopiaSiFalta();

        Assert.Contains("No se borra ningún respaldo", respaldos.Aviso);
        Assert.Equal(10, Directory.GetFiles(Suya(respaldos, Segunda)).Length);
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(bueno))));
    }

    [Fact]
    public async Task Sin_segunda_carpeta_no_hace_nada()
    {
        CrearBase();
        var respaldos = Servicio(null);
        respaldos.Hacer();

        await respaldos.SegundaCopiaSiFalta();

        Assert.Null(respaldos.AvisoSegunda);
        Assert.False(Directory.Exists(Path.Combine(_carpeta, "usb")));
    }

    /// <summary>Revisión del #326 (B2 y B9): una ruta que no sirve no se usa, y la franja dice que no está bien configurada.</summary>
    [Theory]
    [InlineData("respaldos-pos", "no es una ruta completa")]
    [InlineData("%USERPROFILE%/respaldos-pos", "%VARIABLE%")]
    [InlineData("RAIZ", "es la raíz de un disco")]
    [InlineData("RESPALDOS", "es la carpeta de los respaldos de aquí")]
    [InlineData("RESPALDOS/otra", "es la carpeta de los respaldos de aquí")]
    [InlineData("BASE", "es la carpeta de la base")]
    public void Una_ruta_que_no_sirve_no_se_usa_y_se_dice(string ruta, string porque)
    {
        ruta = ruta.Replace("RAIZ", Path.GetPathRoot(_carpeta)!, StringComparison.Ordinal).Replace("RESPALDOS", CarpetaRespaldos, StringComparison.Ordinal)
            .Replace("BASE", _carpeta, StringComparison.Ordinal);

        var opciones = OpcionesRespaldos.De(Configuracion(("Respaldos:SegundaCarpeta", ruta)), CarpetaRespaldos, _carpeta);

        Assert.Null(opciones.SegundaCarpeta);
        Assert.Contains(porque, opciones.Problema);
        var respaldos = Servicio(null);
        respaldos.Opciones = opciones;
        Assert.Equal("La segunda carpeta de respaldos no está bien configurada: avisa al dueño.", respaldos.AvisoSegunda);
        Assert.Contains(porque, respaldos.Fallo);
    }

    /// <summary>
    /// Revisión del #356, C2: unos días de 0 o menos (Respaldos:Dias, los lee Program.cs) van con lo demás de servicio.json que no sirve, y se
    /// dice qué pasa con ellos; unos días buenos, no.
    /// </summary>
    [Theory]
    [InlineData("0", true)]
    [InlineData("-2", true)]
    [InlineData("1", false)]
    [InlineData("30", false)]
    public void Unos_dias_de_0_o_menos_se_dicen_con_lo_que_no_sirve(string dias, bool noSirve)
    {
        var opciones = OpcionesRespaldos.De(Configuracion(("Respaldos:Dias", dias)), CarpetaRespaldos, _carpeta);

        if (noSirve)
            Assert.Equal($"Respaldos:Dias («{dias}») tiene que ser 1 o más: de los respaldos se quedan solo los 5 más recientes, y las bases "
                + "apartadas y las copias de rescate, 7 días.", opciones.Problema);
        else
            Assert.Null(opciones.Problema);
        Assert.Null(opciones.ProblemaSegunda);
    }

    /// <summary>Revisión del #326 (B8 y B9): un tope que no es un número de GB mayor que 0 ya no impide que el servicio arranque: va el de fábrica.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("cinco")]
    [InlineData("2,5")]
    [InlineData("1e400")]
    public void Un_tope_que_no_sirve_va_con_el_de_fabrica_y_se_dice(string tope)
    {
        var opciones = OpcionesRespaldos.De(Configuracion(("Respaldos:TopeGb", tope)), CarpetaRespaldos, _carpeta);

        Assert.Equal(Respaldos.TopePorOmision, opciones.Tope);
        Assert.Equal(Respaldos.TopePorOmision, opciones.TopeSegunda);
        Assert.Contains("Respaldos:TopeGb", opciones.Problema);
        Assert.Contains("se usa 5 GB", opciones.Problema);
        // Revisión del #329 (11): solo va al registro. La franja no dice que la segunda carpeta está mal, si ni siquiera hay.
        Assert.Null(opciones.ProblemaSegunda);
        var respaldos = Servicio(null);
        respaldos.Opciones = opciones;
        Assert.Null(respaldos.AvisoSegunda);
    }

    [Fact]
    public void Los_topes_con_fraccion_y_el_de_la_segunda_carpeta()
    {
        var opciones = OpcionesRespaldos.De(Configuracion(("Respaldos:TopeGb", "2.5"), ("Respaldos:SegundaTopeGb", "20"),
            ("Respaldos:SegundaCarpeta", Segunda)), CarpetaRespaldos, _carpeta);

        Assert.Equal((long)(2.5 * 1024 * 1024 * 1024), opciones.Tope);
        Assert.Equal(20L * 1024 * 1024 * 1024, opciones.TopeSegunda);
        Assert.Equal(Segunda, opciones.SegundaCarpeta);
        Assert.Null(opciones.Problema);
        // Revisión del #329 (11): en GB, como se escriben, y no «2560.0 MB».
        Assert.Contains("hasta 2.5 GB", opciones.Resumen(CarpetaRespaldos, 30));
        Assert.Contains("hasta 20 GB", opciones.Resumen(CarpetaRespaldos, 30));
    }

    /// <summary>Revisión del #326 (B8): el aviso de la segunda carpeta va después de «Queda poco disco»; si fallan las dos copias, se dicen las dos.</summary>
    [Fact]
    public async Task Que_aviso_va_primero()
    {
        CrearBase();
        Respaldos.Hacer(Cadena, CarpetaRespaldos, HoraMexico.ALocal(DateTime.UtcNow).AddHours(-1), "z-2100");
        var respaldos = Servicio(Segunda, new DiscoCon(1));
        respaldos.Hacer();
        await respaldos.SegundaCopiaSiFalta();

        // Fallan las dos: la de aquí (no cabe) va arriba, y dice que tampoco salió la otra.
        Assert.StartsWith("El respaldo de la base no cabe en el disco de esta PC", respaldos.Aviso);
        Assert.EndsWith("Tampoco salió la copia a la segunda carpeta.", respaldos.Aviso);
        Assert.Null(respaldos.AvisoSegunda);

        // Solo la segunda: no tapa a «Queda poco disco» (que la franja revisa antes que esta).
        var soloLaSegunda = Servicio(Segunda);
        soloLaSegunda.Hacer();
        await soloLaSegunda.SegundaCopiaSiFalta();
        Assert.Null(soloLaSegunda.Aviso);
        Assert.NotNull(soloLaSegunda.AvisoSegunda);
    }

    /// <summary>
    /// Revisión del #326 (B7 y B9) y del #329 (2): un error que nadie esperaba no detiene el ciclo de cada hora, y si impide el respaldo, la
    /// franja lo dice. Antes solo los errores de disco o de la base levantaban la franja: los demás quedaban en el registro, cada hora.
    /// </summary>
    [Fact]
    public async Task El_ciclo_de_cada_hora_sigue_aunque_algo_truene_y_la_franja_lo_dice()
    {
        // Una cadena de conexión que no se entiende: truena con un error que no es de disco ni de la base.
        var respaldos = new ServicioRespaldos($"Data Source={Ruta};Palabra Rara=1", CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance);
        using var diario = new RespaldoDiario(respaldos, Configuracion(), new RegistroDePrueba<RespaldoDiario>());

        await diario.StartAsync(CancellationToken.None);
        var aviso = await EsperarAsync(() => Task.FromResult(respaldos.Aviso));

        Assert.StartsWith("No salió el respaldo de la base: avisa al dueño.", aviso);
        Assert.False(diario.ExecuteTask!.IsFaulted);
        await diario.StopAsync(CancellationToken.None);
    }

    /// <summary>Revisión del #329 (2): un error que nadie esperaba al limpiar, ya hecho el respaldo, no lo da por fallido.</summary>
    [Fact]
    public void Un_error_al_limpiar_no_cuenta_como_respaldo_fallido()
    {
        CrearBase();
        var registro = new RegistroDePrueba<ServicioRespaldos>();
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, registro)
        {
            Limpiar = (_, _, _) => throw new InvalidOperationException("algo que nadie esperaba"),
        };

        respaldos.Hacer("z-2100");

        Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        Assert.Null(respaldos.Aviso);
        Assert.Contains(registro.De(LogLevel.Warning), m => m.Contains("no se pudieron borrar los respaldos viejos"));
    }

    // ── Segunda revisión del #329 ──

    private void Vender(decimal total)
    {
        using var conexion = new SqliteConnection(Cadena);
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = $"INSERT INTO Ventas (Total) VALUES ({total.ToString(System.Globalization.CultureInfo.InvariantCulture)})";
        comando.ExecuteNonQuery();
    }

    /// <summary>
    /// Revisión del #329 (1): dos respaldos del mismo minuto (dos cortes Z, dos «Respaldar ahora») llevan el mismo nombre. Con la copia a la
    /// segunda carpeta leyendo el primero, en Windows el segundo no se podía poner encima (el archivo abierto no se deja reemplazar) y fallaba.
    /// Ahora la copia lo suelta y lleva el nuevo. Corre también en el trabajo de Windows del CI (pruebas.yml), que es donde chocaba.
    /// </summary>
    [Fact]
    public async Task Un_respaldo_del_mismo_minuto_no_choca_con_su_copia_a_la_segunda_carpeta()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var leyendo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var veces = 0;
        var respaldos = Servicio(Segunda);
        respaldos.AlLeerParaLaSegunda = async ct =>
        {
            if (Interlocked.Increment(ref veces) > 1)
                return;
            leyendo.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
        };
        respaldos.Hacer("z-2100");
        await leyendo.Task.WaitAsync(Plazo);
        Vender(30);

        respaldos.Hacer("z-2100");

        Assert.Null(respaldos.Aviso);
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        await respaldos.SegundaCopiaSiFalta();
        var copia = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho));
        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
        Assert.Null(respaldos.AvisoSegunda);
        Assert.Empty(Directory.GetFiles(Segunda, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Revisión del #329 (3): un error que nadie esperaba en la copia a la segunda carpeta se dice, y la siguiente copia sale. Antes se quedaba
    /// «en curso» para siempre y ya no se copiaba nada hasta reiniciar.
    /// </summary>
    [Fact]
    public async Task Un_error_que_nadie_esperaba_en_la_copia_se_dice_y_no_la_deja_detenida()
    {
        CrearBase();
        var respaldos = Servicio(null);
        respaldos.Hacer("z-2100");
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        Directory.CreateDirectory(Segunda);
        respaldos.Opciones = Opciones(Segunda);
        var veces = 0;
        respaldos.AlLeerParaLaSegunda = _ => Interlocked.Increment(ref veces) == 1 ? throw new InvalidOperationException("algo que nadie esperaba") : Task.CompletedTask;

        await respaldos.SegundaCopiaSiFalta();

        Assert.NotNull(respaldos.AvisoSegunda);
        Assert.Contains("algo que nadie esperaba", respaldos.Fallo);
        await respaldos.SegundaCopiaSiFalta();
        Assert.Null(respaldos.AvisoSegunda);
        Assert.True(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho))));
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (3): la pantalla dice «con ese tope» solo cuando el tope se llevó un día. Con una historia de menos de
    /// 30 días, con un día sin copia en la orilla vieja y con un tope que solo quita una copia de más, decía «con ese tope hay desde el…»
    /// aunque no se hubiera perdido ningún día.
    /// </summary>
    [Fact]
    public void La_pantalla_no_culpa_al_tope_de_una_historia_joven_ni_de_un_dia_sin_copia()
    {
        CrearBase();
        var modelo = Respaldos.Hacer(Cadena, Path.Combine(_carpeta, "modelo"), DateTime.Now);
        var tamano = new FileInfo(modelo).Length;
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        var ahora = DateTime.UtcNow;
        Directory.CreateDirectory(CarpetaRespaldos);
        // Seis días de historia; hace 5 días no hubo copia (un día cerrado); hace 6, dos.
        PonerCopia(modelo, $"pos-{hoy.AddDays(-6):yyyy-MM-dd}-z-0800.db", ahora.AddDays(-6).AddHours(-2));
        PonerCopia(modelo, $"pos-{hoy.AddDays(-6):yyyy-MM-dd}-z-2100.db", ahora.AddDays(-6));
        foreach (var atras in new[] { 4, 3, 2, 1 })
            PonerCopia(modelo, $"pos-{hoy.AddDays(-atras):yyyy-MM-dd}.db", ahora.AddDays(-atras));
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { Opciones = new(null, 6 * tamano, 6 * tamano) };

        respaldos.Hacer("z-2359");

        // El tope sí quitó una copia (la de más de hace 6 días), pero ningún día.
        Assert.Equal(6, Directory.GetFiles(CarpetaRespaldos).Length);
        Assert.DoesNotContain("con ese tope", respaldos.Guardan);
    }

    private void PonerCopia(string modelo, string nombre, DateTime escrita)
    {
        var ruta = Path.Combine(CarpetaRespaldos, nombre);
        File.Copy(modelo, ruta);
        File.SetLastWriteTimeUtc(ruta, escrita);
    }

    /// <summary>
    /// La historia de la revisión del #329 (5): ayer con tres copias, antier con una y hoy cuatro de «Respaldar ahora». Con un tope de
    /// <paramref name="caben"/> copias, el siguiente respaldo se lleva (o no) días enteros.
    /// </summary>
    private ServicioRespaldos ConLaHistoriaDelTope(int caben, ILogger<ServicioRespaldos> log, Func<DateTime>? reloj = null)
    {
        CrearBase();
        var modelo = Respaldos.Hacer(Cadena, Path.Combine(_carpeta, "modelo"), DateTime.Now);
        var tamano = new FileInfo(modelo).Length;
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        var ahora = DateTime.UtcNow;
        Directory.CreateDirectory(CarpetaRespaldos);
        PonerCopia(modelo, $"pos-{hoy.AddDays(-2):yyyy-MM-dd}.db", ahora.AddDays(-2));
        PonerCopia(modelo, $"pos-{hoy.AddDays(-1):yyyy-MM-dd}-z-0800.db", ahora.AddDays(-1).AddHours(-3));
        PonerCopia(modelo, $"pos-{hoy.AddDays(-1):yyyy-MM-dd}-z-1200.db", ahora.AddDays(-1).AddHours(-2));
        PonerCopia(modelo, $"pos-{hoy.AddDays(-1):yyyy-MM-dd}-z-2100.db", ahora.AddDays(-1).AddHours(-1));
        foreach (var i in Enumerable.Range(1, 4))
            PonerCopia(modelo, $"pos-{hoy:yyyy-MM-dd}-ahora-000{i}.db", ahora.AddMinutes(-60 + i));
        return new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, log) { Opciones = new(null, caben * tamano, caben * tamano), AhoraUtc = reloj ?? (() => DateTime.UtcNow) };
    }

    /// <summary>
    /// Revisión del #329 (5): el registro avisa del tope solo cuando se lleva un día entero. Antes avisaba cada vez que quitaba una copia de
    /// más de un día que seguía teniendo otra, si la historia era más corta que Respaldos:Dias, aunque no se perdiera ningún día.
    /// </summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(5, true)]
    public void El_registro_avisa_del_tope_solo_cuando_se_lleva_un_dia_entero(int caben, bool avisa)
    {
        var registro = new RegistroDePrueba<ServicioRespaldos>();
        var respaldos = ConLaHistoriaDelTope(caben, registro);
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));

        respaldos.Hacer("z-2359");

        Assert.Equal(avisa, registro.De(LogLevel.Warning).Any(m => m.StartsWith("El tope de", StringComparison.Ordinal)));
        if (avisa)
        {
            Assert.Contains(registro.De(LogLevel.Warning), m => m.Contains("se llevó los respaldos de 2 días"));
            // Y la pantalla, con su singular (tercera vuelta): solo queda hoy.
            Assert.EndsWith($"; con ese tope hay desde el {hoy:dd/MM} (1 día)", respaldos.Guardan);
        }
        else
        {
            // Solo se fue una copia de más de ayer; ayer sigue teniendo la suya.
            Assert.Equal(caben, Directory.GetFiles(CarpetaRespaldos).Length);
            Assert.DoesNotContain("con ese tope", respaldos.Guardan);
        }
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (3): con el reloj de la PC atrasado después de que el tope se llevó días, la pantalla no dice «-2
    /// días»: solo desde cuándo.
    /// </summary>
    [Fact]
    public void Con_el_reloj_atrasado_la_pantalla_no_cuenta_dias_negativos()
    {
        var reloj = DateTime.UtcNow;
        var respaldos = ConLaHistoriaDelTope(5, NullLogger<ServicioRespaldos>.Instance, () => reloj);
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(reloj));
        respaldos.Hacer("z-2359");
        Assert.EndsWith("(1 día)", respaldos.Guardan);

        reloj = reloj.AddDays(-3);

        Assert.EndsWith($"; con ese tope hay desde el {hoy:dd/MM}", respaldos.Guardan);
    }

    /// <summary>Revisión del #329, tercera vuelta (3): un tope muy chico no se escribe «0 GB».</summary>
    [Fact]
    public void Un_tope_muy_chico_no_se_escribe_cero_gb()
    {
        Assert.Equal("5 GB", OpcionesRespaldos.EnGb(5L << 30));
        Assert.Equal("2.5 GB", OpcionesRespaldos.EnGb(5L << 29));
        Assert.Equal("3.0 MB", OpcionesRespaldos.EnGb(3L << 20));
        Assert.Equal("1 KB", OpcionesRespaldos.EnGb(1024));
    }

    /// <summary>
    /// Revisión del #329 (6): la subcarpeta se guarda la primera vez y ya no cambia, aunque después la base no se pueda leer (una base dañada,
    /// justo cuando hay que llevar el respaldo de antes del apagón). Antes caía al nombre de la PC, y la subcarpeta vieja ya nunca se podaba.
    /// </summary>
    [Fact]
    public async Task La_subcarpeta_se_guarda_y_no_cambia_si_despues_la_base_no_se_lee()
    {
        var una = await CajaPrincipalAsync("una", "Norte");
        var subcarpeta = una.Subcarpeta();
        var guardada = Path.Combine(_carpeta, "una", ServicioRespaldos.ArchivoDeLaSubcarpeta);
        Assert.Equal(subcarpeta, File.ReadAllText(guardada));
        Assert.StartsWith("Norte-", subcarpeta);

        // La base ya no se lee.
        var ruta = Path.Combine(_carpeta, "una", "pos.db");
        File.WriteAllBytes(ruta, new byte[8192]);
        ServicioRespaldos Otra() => new($"Data Source={ruta};Pooling=False", Path.Combine(_carpeta, "una", "respaldos"), 30, NullLogger<ServicioRespaldos>.Instance);

        Assert.Equal(subcarpeta, Otra().Subcarpeta());
        // Sin lo guardado (nunca se supo), el nombre de la PC: lo dice la plantilla de servicio.json.
        File.Delete(guardada);
        Assert.StartsWith("pc-", Otra().Subcarpeta());
    }

    /// <summary>Revisión del #329 (7 y 12): si lo que se lee de vuelta no es lo que se copió, no queda la copia con el nombre bueno y se dice.</summary>
    [Fact]
    public async Task Si_lo_que_se_lee_de_vuelta_no_cuadra_no_queda_la_copia_y_se_dice()
    {
        CrearBase();
        var respaldos = Servicio(null);
        respaldos.Hacer("z-2100");
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        Directory.CreateDirectory(Segunda);
        respaldos.Opciones = Opciones(Segunda);
        respaldos.AntesDeReleer = temporal =>
        {
            using var archivo = new FileStream(temporal, FileMode.Open, FileAccess.ReadWrite);
            archivo.Position = 200;
            var dato = archivo.ReadByte();
            archivo.Position = 200;
            archivo.WriteByte((byte)(dato ^ 0xFF));
        };

        await respaldos.SegundaCopiaSiFalta();

        Assert.Contains("no cuadra", respaldos.Fallo);
        Assert.NotNull(respaldos.AvisoSegunda);
        Assert.False(File.Exists(Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho))));
        Assert.Empty(Directory.GetFiles(Segunda, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Revisión del #329 (8): con el reloj de la PC atrasado y después corregido, si el siguiente respaldo falla, la limpieza no se lleva el
    /// último que salió (con nombre y hora viejos, por el reloj): los más recientes por hora de escritura eran otros.
    /// </summary>
    [Fact]
    public void Si_falla_el_respaldo_no_se_borra_el_ultimo_que_salio_aunque_el_reloj_estuviera_atrasado()
    {
        CrearBase();
        var ahora = DateTime.UtcNow;
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(ahora));
        Directory.CreateDirectory(CarpetaRespaldos);
        // Cinco buenos de los días de antes de que se atrasara el reloj.
        foreach (var dia in Enumerable.Range(4, 5))
        {
            var ruta = Path.Combine(CarpetaRespaldos, $"pos-{hoy.AddDays(-dia):yyyy-MM-dd}.db");
            File.WriteAllText(ruta, "bueno");
            File.SetLastWriteTimeUtc(ruta, ahora.AddDays(-dia));
        }
        var reloj = ahora.AddDays(-40);
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { AhoraUtc = () => reloj };
        respaldos.Hacer("z-2100");
        var ultimo = Directory.GetFiles(CarpetaRespaldos).Single(a => Path.GetFileName(a).StartsWith($"pos-{HoraMexico.ALocal(reloj):yyyy-MM-dd}", StringComparison.Ordinal));
        // Como lo deja Windows con el reloj atrasado.
        File.SetLastWriteTimeUtc(ultimo, reloj);

        // Se corrige el reloj, y el siguiente respaldo no sale (la base ya no se lee).
        reloj = ahora;
        File.WriteAllBytes(Ruta, new byte[8192]);
        respaldos.Hacer("z-2130");

        Assert.NotNull(respaldos.Aviso);
        Assert.True(File.Exists(ultimo));
    }

    /// <summary>
    /// Revisión del #329 (9): en el disco de la base (una carpeta de Drive en C:), la copia a la segunda carpeta deja el mismo margen libre que
    /// los respaldos de aquí. Antes bastaba con que cupiera el archivo y una décima.
    /// </summary>
    [Fact]
    public async Task En_el_disco_de_la_base_la_segunda_carpeta_deja_el_mismo_margen()
    {
        CrearBase();
        Servicio(null).Hacer("z-2100");
        var tamano = new FileInfo(Assert.Single(Directory.GetFiles(CarpetaRespaldos))).Length;
        Directory.CreateDirectory(Segunda);
        // Aquí todo está en el mismo disco que la base (y en el CI de Windows, en C:).
        var respaldos = Servicio(Segunda, new DiscoCon(tamano * 2, Segunda));

        await respaldos.SegundaCopiaSiFalta();

        Assert.Contains("está en el disco de la base", respaldos.Fallo);
        Assert.Empty(Directory.GetFiles(Segunda, "*", SearchOption.AllDirectories));
    }

    /// <summary>Revisión del #329 (11): dos llamadas seguidas no dicen que la copia «lleva más de 30 minutos» con la hora de una copia de antes.</summary>
    [Fact]
    public async Task Dos_llamadas_seguidas_no_dicen_que_la_copia_lleva_demasiado()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            Opciones = Opciones(Segunda),
            LimiteDeLaCopia = TimeSpan.FromSeconds(1),
        };
        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();
        await Task.Delay(TimeSpan.FromSeconds(1.5));

        respaldos.Hacer("z-2130");
        var primera = respaldos.SegundaCopiaSiFalta();
        var segunda = respaldos.SegundaCopiaSiFalta();
        await Task.WhenAll(primera, segunda);

        Assert.Null(respaldos.AvisoSegunda);
    }

    /// <summary>Revisión del #329 (12): una copia que se atora se corta en su límite (30 minutos; aquí, un momento), sin dejar nada a medias.</summary>
    [Fact]
    public async Task Una_copia_que_se_atora_se_corta_en_su_limite_sin_dejar_nada()
    {
        CrearBase();
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { LimiteDeLaCopia = TimeSpan.FromMilliseconds(500) };
        respaldos.Hacer("z-2100");
        Directory.CreateDirectory(Segunda);
        respaldos.Opciones = Opciones(Segunda);
        respaldos.AlLeerParaLaSegunda = ct => Task.Delay(Timeout.Infinite, ct);

        await respaldos.SegundaCopiaSiFalta().WaitAsync(Plazo);

        Assert.Contains("tardó más de", respaldos.Fallo);
        Assert.NotNull(respaldos.AvisoSegunda);
        Assert.Empty(Directory.GetFiles(Segunda, "*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Revisión del #329 (12): el servicio que se detiene a media copia la corta sin dejar el temporal y sin franja; al volver a arrancar, la
    /// copia sale entera.
    /// </summary>
    [Fact]
    public async Task El_servicio_que_se_detiene_a_media_copia_no_deja_nada_y_al_arrancar_la_vuelve_a_hacer()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var leyendo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            AlLeerParaLaSegunda = async ct =>
            {
                leyendo.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
        };
        using (var diario = new RespaldoDiario(respaldos, Configuracion(("Respaldos:SegundaCarpeta", Segunda)), new RegistroDePrueba<RespaldoDiario>()))
        {
            await diario.StartAsync(CancellationToken.None);
            await leyendo.Task.WaitAsync(Plazo);

            await diario.StopAsync(CancellationToken.None);
        }

        Assert.Empty(Directory.GetFiles(Segunda, "*", SearchOption.AllDirectories));
        Assert.Null(respaldos.AvisoSegunda);
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));

        var alArrancar = Servicio(Segunda);
        await alArrancar.SegundaCopiaSiFalta();

        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(Path.Combine(Suya(alArrancar, Segunda), Path.GetFileName(hecho))));
    }

    /// <summary>Revisión del #329 (12): la segunda carpeta se poda con su propio tope (Respaldos:SegundaTopeGb), y la de aquí con el suyo.</summary>
    [Fact]
    public async Task La_segunda_carpeta_se_poda_con_su_propio_tope()
    {
        CrearBase();
        var modelo = Respaldos.Hacer(Cadena, Path.Combine(_carpeta, "modelo"), DateTime.Now);
        var tamano = new FileInfo(modelo).Length;
        Directory.CreateDirectory(Segunda);
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            Opciones = new(Segunda, Respaldos.TopePorOmision, 6 * tamano),
        };
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        Directory.CreateDirectory(Suya(respaldos, Segunda));
        Directory.CreateDirectory(CarpetaRespaldos);
        foreach (var dia in Enumerable.Range(1, 6))
        {
            foreach (var carpeta in new[] { Suya(respaldos, Segunda), CarpetaRespaldos })
            {
                var ruta = Path.Combine(carpeta, $"pos-{hoy.AddDays(-dia):yyyy-MM-dd}.db");
                File.Copy(modelo, ruta);
                File.SetLastWriteTimeUtc(ruta, DateTime.UtcNow.AddDays(-dia));
            }
        }

        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();

        Assert.Equal(6, Directory.GetFiles(Suya(respaldos, Segunda)).Length);
        Assert.Equal(7, Directory.GetFiles(CarpetaRespaldos).Length);
    }

    /// <summary>
    /// Revisión del #329 (12): el orden de la franja como lo arma <c>/api/estado</c>. Con poco disco y la segunda carpeta que falta, va «Queda
    /// poco disco»; sin lo del disco, el de la segunda carpeta.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task La_franja_de_la_api_pone_primero_el_disco_y_despues_la_segunda_carpeta(bool pocoDisco)
    {
        await using var servicio = await ServicioDePrueba.CrearEnCarpetaAsync(_carpeta,
            s => s.Replace(ServiceDescriptor.Singleton<IEspacioEnDisco>(new DiscoCon(pocoDisco ? 1610612736 : null))),
            ("Respaldos:Activo", "true"), ("Respaldos:SegundaCarpeta", Segunda));
        var http = servicio.Fabrica.CreateClient();
        var respaldos = servicio.Fabrica.Services.GetRequiredService<ServicioRespaldos>();
        await EsperarAsync(() => Task.FromResult(respaldos.AvisoSegunda));

        var aviso = (await http.GetFromJsonAsync<EstadoServicioDto>("api/estado"))!.AvisoRespaldos;

        Assert.Null(respaldos.Aviso);
        if (pocoDisco)
            Assert.StartsWith("Queda poco disco en esta PC", aviso);
        else
            Assert.StartsWith("No se pudo copiar el respaldo a la segunda carpeta", aviso);
    }

    /// <summary>Revisión del #329 (12): las rutas de Windows. «E:carpeta» no es completa; una carpeta compartida (\\pc\carpeta\…) sí sirve.</summary>
    [Fact]
    public void Las_rutas_de_windows()
    {
        Assert.Contains("no es una ruta completa", OpcionesRespaldos.PorQueNoSirve("E:respaldos-pos", CarpetaRespaldos, _carpeta));
        if (!OperatingSystem.IsWindows())
            return;
        Assert.Null(OpcionesRespaldos.PorQueNoSirve(@"\\otra-pc\respaldos\pos", CarpetaRespaldos, _carpeta));
        Assert.Contains("es la raíz de un disco", OpcionesRespaldos.PorQueNoSirve(@"\\otra-pc\respaldos", CarpetaRespaldos, _carpeta));
        Assert.Contains("es la raíz de un disco", OpcionesRespaldos.PorQueNoSirve(@"E:\", CarpetaRespaldos, _carpeta));
    }

    /// <summary>A12-04: el chip «Sin internet» ya no promete un respaldo fuera de la tienda, que no existe.</summary>
    [Fact]
    public void El_chip_sin_internet_no_promete_un_respaldo_fuera_de_la_tienda()
    {
        var titulo = PapeleriaPos.Interfaz.Componentes.EstadoCaja.Titulo(AvisosDeRed.SinInternet);

        Assert.DoesNotContain("respaldo", titulo, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(AvisosDeRed.SinInternet, titulo);
    }

    // ── Tercera revisión del #329 ──

    /// <summary>
    /// Revisión del #329, tercera vuelta (1): el respaldo de aquí nunca depende de la segunda carpeta. Con la copia atorada (un aparato colgado
    /// que no hace caso al aviso de cortarse, o su último vaciado al disco, que no se puede cortar), un respaldo con el mismo nombre esperaba
    /// 10 s y, en Windows, fallaba. Ahora el de antes se aparta aunque siga abierto y el nuevo sale enseguida. Al soltarse la copia, la segunda
    /// carpeta se queda con el nuevo. Corre también en el trabajo de Windows del CI (pruebas.yml).
    /// </summary>
    [Theory]
    [InlineData("al leer")]
    [InlineData("al vaciar")]
    public async Task Un_respaldo_del_mismo_minuto_no_espera_a_una_copia_atorada(string donde)
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        using var suelta = new ManualResetEventSlim();
        var atorada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var veces = 0;
        void Atorar()
        {
            if (Interlocked.Increment(ref veces) > 1)
                return;
            atorada.TrySetResult();
            suelta.Wait(Plazo);
        }
        var respaldos = Servicio(Segunda);
        if (donde == "al leer")
            respaldos.AlLeerParaLaSegunda = _ =>
            {
                Atorar();
                return Task.CompletedTask;
            };
        else
            respaldos.AntesDeVaciar = Atorar;
        try
        {
            respaldos.Hacer("z-2100");
            await atorada.Task.WaitAsync(Plazo);
            Vender(30);
            var antes = File.ReadAllBytes(Assert.Single(Directory.GetFiles(CarpetaRespaldos)));

            var reloj = System.Diagnostics.Stopwatch.StartNew();
            respaldos.Hacer("z-2100");

            Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(5), $"El respaldo esperó a la copia ({reloj.Elapsed}).");
            Assert.False(suelta.IsSet);
            Assert.Null(respaldos.Aviso);
            var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
            Assert.NotEqual(antes, File.ReadAllBytes(hecho));
        }
        finally
        {
            suelta.Set();
        }

        var nuevo = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        var copia = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(nuevo));
        await EsperarAsync(async () =>
        {
            await respaldos.SegundaCopiaSiFalta();
            return File.Exists(copia) && File.ReadAllBytes(copia).AsSpan().SequenceEqual(File.ReadAllBytes(nuevo)) ? "listo" : null;
        });
        Assert.Null(respaldos.AvisoSegunda);
        Assert.Empty(Directory.GetFiles(CarpetaRespaldos, "*.tmp*"));
        Assert.Empty(Directory.GetFiles(Segunda, "*.tmp*", SearchOption.AllDirectories));
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (2): dos respaldos del mismo minuto, con una base chica, salen del mismo largo y a menos de 2 s. Con
    /// «el mismo largo y la hora a 2 s», la segunda carpeta se quedaba con el primero bajo ese nombre, sin aviso. Ahora va la hora exacta.
    /// </summary>
    [Fact]
    public async Task El_segundo_respaldo_del_mismo_minuto_llega_aunque_tenga_el_mismo_largo()
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var respaldos = Servicio(Segunda);
        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        var copia = Path.Combine(Suya(respaldos, Segunda), Path.GetFileName(hecho));
        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
        var largo = new FileInfo(hecho).Length;

        // Mismo largo: se cambia un total, no se agrega nada.
        using (var conexion = new SqliteConnection(Cadena))
        {
            conexion.Open();
            using var comando = conexion.CreateCommand();
            comando.CommandText = "UPDATE Ventas SET Total = 99.5";
            comando.ExecuteNonQuery();
        }
        respaldos.Hacer("z-2100");
        await respaldos.SegundaCopiaSiFalta();

        Assert.Equal(largo, new FileInfo(hecho).Length);
        Assert.True((File.GetLastWriteTimeUtc(copia) - File.GetLastWriteTimeUtc(hecho)).Duration() < TimeSpan.FromSeconds(2));
        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (2), recién arrancado (este servicio no la llevó): si allá la hora no es la exacta (FAT32 o la nube la
    /// redondean), se compara la huella. La misma, no se vuelve a copiar; otra del mismo largo, sí.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Recien_arrancado_con_la_hora_redondeada_alla_se_compara_la_huella(bool otra)
    {
        CrearBase();
        Directory.CreateDirectory(Segunda);
        var antes = Servicio(Segunda);
        antes.Hacer("z-2100");
        await antes.SegundaCopiaSiFalta();
        var hecho = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        var copia = Path.Combine(Suya(antes, Segunda), Path.GetFileName(hecho));
        if (otra)
        {
            using var archivo = new FileStream(copia, FileMode.Open, FileAccess.ReadWrite);
            archivo.Position = 200;
            var dato = archivo.ReadByte();
            archivo.Position = 200;
            archivo.WriteByte((byte)(dato ^ 0xFF));
        }
        var redondeada = File.GetLastWriteTimeUtc(hecho).AddSeconds(1);
        File.SetLastWriteTimeUtc(copia, redondeada);

        await Servicio(Segunda).SegundaCopiaSiFalta();

        Assert.Equal(File.ReadAllBytes(hecho), File.ReadAllBytes(copia));
        // Volverla a copiar le pone la hora exacta del respaldo; si no se copió, se queda la redondeada.
        Assert.Equal(otra ? File.GetLastWriteTimeUtc(hecho) : redondeada, File.GetLastWriteTimeUtc(copia));
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (4): con el nombre de una sucursal largo, la subcarpeta se escribía de hasta 49 letras y se leía de
    /// hasta 40: lo guardado nunca se usaba, y con la base ilegible caía otra vez al nombre de la PC. Ahora un solo límite, y un nombre cortado
    /// no termina en guion (con el Id quedaría «--», que al leerlo tampoco es el mismo).
    /// </summary>
    [Fact]
    public async Task Con_el_nombre_de_la_sucursal_largo_la_subcarpeta_guardada_se_lee()
    {
        var una = await CajaPrincipalAsync("una", new string('N', 30) + " Centro de la ciudad, junto al mercado");
        var subcarpeta = una.Subcarpeta();
        Assert.True(subcarpeta.Length <= ServicioRespaldos.LargoDeLaSubcarpeta, subcarpeta);
        Assert.DoesNotContain("--", subcarpeta);
        Assert.Equal(subcarpeta, File.ReadAllText(Path.Combine(_carpeta, "una", ServicioRespaldos.ArchivoDeLaSubcarpeta)));

        // La base ya no se lee: se usa la guardada.
        var ruta = Path.Combine(_carpeta, "una", "pos.db");
        File.WriteAllBytes(ruta, new byte[8192]);
        var otra = new ServicioRespaldos($"Data Source={ruta};Pooling=False", Path.Combine(_carpeta, "una", "respaldos"), 30, NullLogger<ServicioRespaldos>.Instance);

        Assert.Equal(subcarpeta, otra.Subcarpeta());
    }

    /// <summary>
    /// Revisión del #329, tercera vuelta (4): un respaldos-subcarpeta.txt con algo que no es un nombre de subcarpeta (una ruta, espacios, más
    /// largo que el límite) no se usa: se vuelve a sacar de la base y se guarda el bueno.
    /// </summary>
    [Theory]
    [InlineData("..\\afuera")]
    [InlineData("../afuera")]
    [InlineData("con espacios")]
    [InlineData("Norte--1234abcd")]
    [InlineData("-Norte-1234abcd")]
    [InlineData("NNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNNN")]
    public async Task Un_archivo_de_la_subcarpeta_con_algo_que_no_sirve_no_se_usa(string contenido)
    {
        var una = await CajaPrincipalAsync("una", "Norte");
        var buena = una.Subcarpeta();
        var guardada = Path.Combine(_carpeta, "una", ServicioRespaldos.ArchivoDeLaSubcarpeta);
        File.WriteAllText(guardada, contenido);
        ServicioRespaldos Otra() => new($"Data Source={Path.Combine(_carpeta, "una", "pos.db")};Pooling=False", Path.Combine(_carpeta, "una", "respaldos"), 30,
            NullLogger<ServicioRespaldos>.Instance);

        Assert.Equal(buena, Otra().Subcarpeta());
        Assert.Equal(buena, File.ReadAllText(guardada));
    }

    // ── Cuarta revisión del #329 ──

    /// <summary>
    /// Revisión del #329, cuarta vuelta (2): «con ese tope hay desde…» se guarda en la carpeta de los respaldos y se lee al arrancar. Antes vivía
    /// en memoria: en una tienda que apaga cada noche, la pantalla lo callaba casi todo el día, hasta la limpieza que se llevara un día.
    /// </summary>
    [Fact]
    public void La_pantalla_dice_con_ese_tope_tambien_recien_arrancada()
    {
        var respaldos = ConLaHistoriaDelTope(5, NullLogger<ServicioRespaldos>.Instance);
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));
        respaldos.Hacer("z-2359");
        Assert.EndsWith($"; con ese tope hay desde el {hoy:dd/MM} (1 día)", respaldos.Guardan);

        // Al día siguiente, la PC se prende: otro servicio, sin ninguna limpieza todavía.
        var otro = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance) { Opciones = respaldos.Opciones };
        Assert.EndsWith($"; con ese tope hay desde el {hoy:dd/MM} (1 día)", otro.Guardan);

        // Una limpieza que solo quita una copia de más no lo quita.
        otro.Hacer("z-2358");
        Assert.EndsWith($"; con ese tope hay desde el {hoy:dd/MM} (1 día)", otro.Guardan);
        Assert.True(File.Exists(Path.Combine(CarpetaRespaldos, ServicioRespaldos.ArchivoDelTope)));
    }

    /// <summary>Revisión del #329, cuarta vuelta (2): lo guardado que no se entiende no se dice.</summary>
    [Fact]
    public void Lo_guardado_del_tope_que_no_se_entiende_no_se_dice()
    {
        Directory.CreateDirectory(CarpetaRespaldos);
        File.WriteAllText(Path.Combine(CarpetaRespaldos, ServicioRespaldos.ArchivoDelTope), "ayer");

        Assert.DoesNotContain("con ese tope", Servicio(null).Guardan);
    }

    /// <summary>
    /// Revisión del #329, cuarta vuelta (1), con el servicio: un respaldo que se quedó apartado sin su nombre (un corte justo al poner uno del
    /// mismo minuto) vuelve a su nombre al arrancar, y ya no se hace otro del día.
    /// </summary>
    [Fact]
    public void Al_arrancar_un_respaldo_apartado_vuelve_a_su_nombre()
    {
        CrearBase();
        Servicio(null).DiarioSiFalta();
        var delDia = Assert.Single(Directory.GetFiles(CarpetaRespaldos));
        var hecho = File.ReadAllBytes(delDia);
        File.Move(delDia, delDia + ".tmp-apartado-0123456789abcdef");

        Servicio(null).DiarioSiFalta();

        Assert.Equal([delDia], Directory.GetFiles(CarpetaRespaldos));
        Assert.Equal(hecho, File.ReadAllBytes(delDia));
    }

    /// <summary>
    /// Revisión del #329, quinta vuelta: la revisión de cada hora no regresa a su nombre el respaldo que un Poner tiene apartado a media vuelta.
    /// Aquí el de antes «sigue abierto por la copia» (no se deja reemplazar mientras exista con su nombre), así que Poner lo aparta, y se detiene
    /// justo antes de poner el nuevo mientras corre la revisión. Sin el candado, la revisión lo regresaba, el nuevo ya no cabía en el nombre y
    /// ese respaldo fallaba: el nombre se quedaba con el de antes (y la franja la quitaba el del día que la revisión hace después).
    /// </summary>
    [Fact]
    public async Task La_revision_de_cada_hora_no_regresa_un_apartado_a_media_vuelta()
    {
        CrearBase();
        using var sigue = new ManualResetEventSlim();
        var enMedio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detener = false;
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            Opciones = Opciones(null),
            Mover = (de, a, encima) =>
            {
                var esElNuevo = de.EndsWith(".tmp", StringComparison.Ordinal);
                if (esElNuevo && Volatile.Read(ref detener) && !enMedio.Task.IsCompleted && File.Exists(de) && !File.Exists(a))
                {
                    enMedio.TrySetResult();
                    sigue.Wait(Plazo);
                }
                // El de antes, con su nombre, lo tiene abierto la copia: no se deja reemplazar.
                if (esElNuevo && File.Exists(a))
                    throw new IOException("Lo tiene abierto la copia a la segunda carpeta.");
                File.Move(de, a, encima);
            },
        };
        respaldos.Hacer("z-2100");
        Vender(30);
        Volatile.Write(ref detener, true);

        var segundo = Task.Run(() => respaldos.Hacer("z-2100"));
        await enMedio.Task.WaitAsync(Plazo);
        var revision = Task.Run(respaldos.DiarioSiFalta);
        // Que la revisión alcance a correr mientras Poner está detenido (sin el candado, ahí regresaba el apartado).
        await Task.Delay(500);
        sigue.Set();
        await segundo.WaitAsync(Plazo);
        await revision.WaitAsync(Plazo);

        Assert.Null(respaldos.Aviso);
        Assert.Empty(Directory.GetFiles(CarpetaRespaldos, "*.tmp*"));
        var nombre = Path.Combine(CarpetaRespaldos, $"pos-{HoraMexico.ALocal(DateTime.UtcNow):yyyy-MM-dd}-z-2100.db");
        using var conexion = new SqliteConnection($"Data Source={nombre};Pooling=False;Mode=ReadOnly");
        conexion.Open();
        using var comando = conexion.CreateCommand();
        comando.CommandText = "SELECT COUNT(*) FROM Ventas";
        Assert.Equal(2L, comando.ExecuteScalar());
    }
}
