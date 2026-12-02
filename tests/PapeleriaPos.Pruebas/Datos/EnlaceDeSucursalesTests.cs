using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El enlace de una sucursal con el central (docs/propuestas/central-subida-y-cuadre.md, «El enlace»): código de un solo uso con vencimiento
/// y tope de intentos, llave que se da una vez, y en central.db solo huellas.
/// </summary>
public sealed class EnlaceDeSucursalesTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-enlace-{Guid.NewGuid():N}");
    private readonly RelojDePrueba _reloj = RelojDePrueba.AlMediodia();
    private EnlaceDeSucursales _enlace = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_carpeta);
        await CentralDbContext.PrepararAsync(_carpeta);
        _enlace = new EnlaceDeSucursales(_carpeta, _reloj);
    }

    public Task DisposeAsync()
    {
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
        return Task.CompletedTask;
    }

    private async Task<string> CentralDbEnTextoAsync()
    {
        await using (var db = new CentralDbContext(CentralDbContext.Opciones(_carpeta)))
            await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)");
        return Encoding.Latin1.GetString(await File.ReadAllBytesAsync(Path.Combine(_carpeta, CentralDbContext.Archivo)));
    }

    [Fact]
    public async Task El_codigo_se_cambia_una_vez_por_la_llave_y_solo_quedan_huellas()
    {
        var sucursal = Guid.NewGuid();
        var (codigo, vence) = await _enlace.GenerarCodigoAsync();
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", codigo);
        Assert.Equal(_reloj.AhoraUtc + EnlaceDeSucursales.Vigencia, vence);

        // Como lo teclee quien enlaza: en minúsculas y sin guiones también sirve.
        var enlazada = Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync($" {codigo.Replace("-", "").ToLowerInvariant()} ", sucursal, "Matriz"));
        Assert.Equal(sucursal, enlazada.Sucursal);
        Assert.Equal(43, enlazada.Llave.Length);
        Assert.Equal(sucursal, await _enlace.SucursalDeLaLlaveAsync(enlazada.Llave));
        Assert.Null(await _enlace.SucursalDeLaLlaveAsync(enlazada.Llave + "x"));
        Assert.Null(await _enlace.SucursalDeLaLlaveAsync(null));

        // De un solo uso.
        Assert.IsType<ResultadoDelEnlace.CodigoQueNoSirve>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), "Otra"));
        // En central.db ni la llave ni el código: solo sus huellas.
        var texto = await CentralDbEnTextoAsync();
        Assert.DoesNotContain(enlazada.Llave, texto, StringComparison.Ordinal);
        Assert.DoesNotContain(EnlaceDeSucursales.Normalizar(codigo), texto, StringComparison.Ordinal);
        Assert.Contains(EnlaceDeSucursales.Huella(enlazada.Llave), texto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_nombre_de_la_sucursal_va_en_una_linea_y_con_limite()
    {
        var (codigo, _) = await _enlace.GenerarCodigoAsync();
        Assert.IsType<ResultadoDelEnlace.Invalido>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), "Matriz\nAviso falso"));
        Assert.IsType<ResultadoDelEnlace.Invalido>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), new string('M', 101)));
        // El código no se gastó.
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), new string('M', 100)));
    }

    [Fact]
    public async Task Un_codigo_vencido_no_sirve()
    {
        var (codigo, _) = await _enlace.GenerarCodigoAsync();
        _reloj.Avanzar(EnlaceDeSucursales.Vigencia);
        Assert.IsType<ResultadoDelEnlace.CodigoQueNoSirve>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), "Matriz"));
    }

    [Fact]
    public async Task Al_quinto_intento_que_no_sirve_se_anulan_los_vigentes()
    {
        var (codigo, _) = await _enlace.GenerarCodigoAsync();
        var (otro, _) = await _enlace.GenerarCodigoAsync();
        for (var i = 0; i < EnlaceDeSucursales.IntentosMaximos - 1; i++)
            Assert.IsType<ResultadoDelEnlace.CodigoQueNoSirve>(await _enlace.EnlazarAsync("AAAA-AAAA-AAAA", Guid.NewGuid(), "Intruso"));
        // Cuatro todavía no: el bueno sirve.
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync(codigo, Guid.NewGuid(), "Matriz"));

        Assert.IsType<ResultadoDelEnlace.CodigoQueNoSirve>(await _enlace.EnlazarAsync("no sirve", Guid.NewGuid(), "Intruso"));

        // El quinto anuló el que quedaba: ya no sirve aunque sea el bueno.
        Assert.IsType<ResultadoDelEnlace.CodigoQueNoSirve>(await _enlace.EnlazarAsync(otro, Guid.NewGuid(), "Sucursal 2"));
        // Uno nuevo sí.
        var (nuevo, _) = await _enlace.GenerarCodigoAsync();
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync(nuevo, Guid.NewGuid(), "Sucursal 2"));
    }

    [Fact]
    public async Task Una_sucursal_enlazada_solo_cambia_de_llave_con_un_codigo_para_ella()
    {
        var (matriz, sucursal2) = (Guid.NewGuid(), Guid.NewGuid());
        var primera = Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync((await _enlace.GenerarCodigoAsync()).Codigo, matriz, "Matriz"));
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync((await _enlace.GenerarCodigoAsync()).Codigo, sucursal2, "Sucursal 2"));

        // Con un código normal, no: y el código no se gasta.
        var (normal, _) = await _enlace.GenerarCodigoAsync();
        Assert.IsType<ResultadoDelEnlace.YaEnlazada>(await _enlace.EnlazarAsync(normal, matriz, "Matriz"));
        // Uno para volver a enlazar otra sucursal tampoco.
        var (paraLaOtra, _) = await _enlace.GenerarCodigoAsync(reenlaza: sucursal2);
        Assert.IsType<ResultadoDelEnlace.YaEnlazada>(await _enlace.EnlazarAsync(paraLaOtra, matriz, "Matriz"));
        // Ni para una que no está enlazada.
        Assert.IsType<ResultadoDelEnlace.YaEnlazada>(await _enlace.EnlazarAsync(paraLaOtra, Guid.NewGuid(), "Nueva"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _enlace.GenerarCodigoAsync(reenlaza: Guid.NewGuid()));

        var (reenlazar, _) = await _enlace.GenerarCodigoAsync(reenlaza: matriz);
        var segunda = Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync(reenlazar, matriz, "Matriz"));

        Assert.NotEqual(primera.Llave, segunda.Llave);
        Assert.Null(await _enlace.SucursalDeLaLlaveAsync(primera.Llave));
        Assert.Equal(matriz, await _enlace.SucursalDeLaLlaveAsync(segunda.Llave));
        // El código normal de arriba sigue vigente para una sucursal nueva.
        Assert.IsType<ResultadoDelEnlace.Enlazada>(await _enlace.EnlazarAsync(normal, Guid.NewGuid(), "Sucursal 3"));
    }
}
