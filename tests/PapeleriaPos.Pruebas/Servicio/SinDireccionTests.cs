using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Una petición sin dirección (las llamadas dentro del proceso de las pruebas) solo se salta el filtro de la sesión y cuenta como desde esta
/// PC en el anfitrión de las pruebas, con su marca (<see cref="SinDireccionEsDeLasPruebas"/>; auditoría 2, 2G, cerrado por omisión). El
/// servicio de verdad no la registra, y sin ella no hay excepción.
/// </summary>
public sealed class SinDireccionTests : IAsyncLifetime
{
    private ServicioDePrueba _sinLaMarca = null!;
    private ServicioDePrueba _conLaMarca = null!;

    public async Task InitializeAsync()
    {
        _sinLaMarca = await ServicioDePrueba.CrearSinLaMarcaAsync();
        _conLaMarca = await ServicioDePrueba.CrearAsync();
    }

    public async Task DisposeAsync()
    {
        await _sinLaMarca.DisposeAsync();
        await _conLaMarca.DisposeAsync();
    }

    /// <summary>Una caja de otra PC con su llave de la forma nueva, puesta directo en la base.</summary>
    private static async Task<(Guid Sucursal, Guid Cajero, string Llave)> CajaAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        var caja = await db.Cajas.FirstAsync(c => c.Activa);
        var llave = LlaveCaja.Nueva();
        await db.Cajas.Where(c => c.Id == caja.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.LlaveHuella, LlaveCaja.Huella(llave, TipoEquipo.Caja)));
        servicio.Fabrica.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
        var cajero = await db.Usuarios.Where(u => u.NombreUsuario == "cajero").Select(u => u.Id).SingleAsync();
        return (caja.SucursalId, cajero, llave);
    }

    private static Task<HttpResponseMessage> PermisosAsync(ServicioDePrueba servicio, Guid sucursal, Guid cajero, string? llave)
    {
        var http = servicio.Fabrica.CreateClient();
        if (llave is not null)
            http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        return http.GetAsync($"api/usuarios/{cajero}/permisos?sucursalId={sucursal}");
    }

    [Fact]
    public void El_servicio_de_verdad_no_registra_la_marca()
    {
        Assert.Null(_sinLaMarca.Fabrica.Services.GetService<SinDireccionEsDeLasPruebas>());
        Assert.NotNull(_conLaMarca.Fabrica.Services.GetService<SinDireccionEsDeLasPruebas>());
        // Ni la registra nada del código del servicio: solo el anfitrión de las pruebas.
        var src = Path.Combine(PapeleriaPos.Pruebas.Instalacion.ServicioJsonTests.RaizDelRepositorio(), "src");
        var quienLaRegistra = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(a => !a.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(a => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(a),
                $@"Add\w*<\s*(\w+\.)*{nameof(SinDireccionEsDeLasPruebas)}\s*>|new\s+(\w+\.)*{nameof(SinDireccionEsDeLasPruebas)}\s*\("));
        Assert.Empty(quienLaRegistra);
    }

    [Fact]
    public async Task Sin_la_marca_una_llamada_sin_direccion_pide_la_sesion_y_no_es_de_esta_pc()
    {
        var (sucursal, cajero, llave) = await CajaAsync(_sinLaMarca);

        var conLlave = await PermisosAsync(_sinLaMarca, sucursal, cajero, llave);
        Assert.Equal(HttpStatusCode.Unauthorized, conLlave.StatusCode);
        Assert.Equal(SesionEnLasRutas.CodigoSesionRequerida, (await conLlave.Content.ReadFromJsonAsync<ErrorDto>())?.Codigo);
        // Sin llave tampoco cuenta como desde esta PC.
        Assert.Equal(HttpStatusCode.Unauthorized, (await PermisosAsync(_sinLaMarca, sucursal, cajero, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _sinLaMarca.Fabrica.CreateClient().GetAsync("api/cajas")).StatusCode);
    }

    [Fact]
    public async Task Con_la_marca_la_llamada_sin_direccion_de_las_pruebas_es_como_desde_esta_pc()
    {
        var (sucursal, cajero, llave) = await CajaAsync(_conLaMarca);

        Assert.True((await PermisosAsync(_conLaMarca, sucursal, cajero, llave)).IsSuccessStatusCode);
        Assert.True((await _conLaMarca.Fabrica.CreateClient().GetAsync("api/cajas")).IsSuccessStatusCode);
    }
}
