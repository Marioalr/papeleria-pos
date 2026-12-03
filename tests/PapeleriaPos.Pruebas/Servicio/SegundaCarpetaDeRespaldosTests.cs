using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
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

    /// <summary>Revisión del #326 (B7 y B9): un error que nadie esperaba no detiene el ciclo de cada hora.</summary>
    [Fact]
    public async Task El_ciclo_de_cada_hora_sigue_aunque_algo_truene()
    {
        CrearBase();
        var respaldos = new ServicioRespaldos(Cadena, CarpetaRespaldos, 30, NullLogger<ServicioRespaldos>.Instance)
        {
            Limpiar = (_, _, _) => throw new InvalidOperationException("algo que nadie esperaba"),
        };
        var registro = new RegistroDePrueba<RespaldoDiario>();
        using var diario = new RespaldoDiario(respaldos, Configuracion(), registro);

        await diario.StartAsync(CancellationToken.None);
        await EsperarAsync(() => Task.FromResult(registro.De(LogLevel.Error).FirstOrDefault()));

        Assert.False(diario.ExecuteTask!.IsFaulted);
        await diario.StopAsync(CancellationToken.None);
    }

    /// <summary>A12-04: el chip «Sin internet» ya no promete un respaldo fuera de la tienda, que no existe.</summary>
    [Fact]
    public void El_chip_sin_internet_no_promete_un_respaldo_fuera_de_la_tienda()
    {
        var titulo = PapeleriaPos.Interfaz.Componentes.EstadoCaja.Titulo(AvisosDeRed.SinInternet);

        Assert.DoesNotContain("respaldo", titulo, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(AvisosDeRed.SinInternet, titulo);
    }
}
