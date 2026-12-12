using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La base de prueba con otra sucursal, «Zeta», y esta instalación de esa (revisión del PR #265): lo que antes tomaba la primera por nombre
/// o por serie (la Matriz, con su caja sin letra) ahora va a la de esta instalación. Y sin la fila, con las dos, nada adivina pero el
/// alta sigue identificando a quien llama.
/// </summary>
public sealed class IdentidadConDosSucursalesApiTests
{
    /// <summary>Agrega «Zeta» con su caja «Z» y, si se pide, dice que esta instalación es de ella; sin la fila, la quita.</summary>
    private static async Task<Guid> ZetaAsync(ServicioDePrueba servicio, bool estaEsZeta)
    {
        await using var db = servicio.Base();
        var zeta = new Sucursal { Clave = "Z", Nombre = "Zeta" };
        db.Sucursales.Add(zeta);
        db.Cajas.Add(new Caja { SucursalId = zeta.Id, Nombre = "Caja de Zeta", Serie = "Z" });
        await db.SaveChangesAsync();
        if (estaEsZeta)
            await db.Instalacion.ExecuteUpdateAsync(s => s.SetProperty(i => i.SucursalId, zeta.Id));
        else
            await db.Instalacion.ExecuteDeleteAsync();
        return zeta.Id;
    }

    /// <summary>Otra PC, por la red cifrada (auditoría 2, 2G: por el HTTP de la red ya no se da de alta).</summary>
    private static HttpClient DesdeLaRed(ServicioDePrueba servicio, string ip = "192.168.1.70") =>
        servicio.Fabrica.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new DesdeLaIp(ip))))
            .CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://192.168.1.10:5082/") });

    [Fact]
    public async Task Las_cajas_y_el_alta_traen_primero_la_sucursal_de_esta_instalacion()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var zeta = await ZetaAsync(servicio, estaEsZeta: true);

        // Antes, la primera por serie: la caja sin letra de la Matriz.
        var cajas = (await servicio.Fabrica.CreateClient().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!;
        Assert.Equal(("Z", zeta), (cajas[0].Serie, cajas[0].SucursalId));
        Assert.Contains(cajas, c => c.SucursalId != zeta);

        // Antes, la primera por nombre: la Matriz.
        var opciones = await servicio.Fabrica.CreateClient().PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("dueno", "3333"));
        Assert.Equal(HttpStatusCode.OK, opciones.StatusCode);
        var sucursales = (await opciones.Content.ReadFromJsonAsync<List<SucursalAltaDto>>())!;
        Assert.Equal(["Zeta", "Matriz"], sucursales.Select(s => s.Nombre));
    }

    [Fact]
    public async Task El_tope_de_pin_malos_de_un_aparato_se_anota_en_la_sucursal_de_esta_instalacion()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var zeta = await ZetaAsync(servicio, estaEsZeta: true);
        var red = DesdeLaRed(servicio);

        for (var i = 0; i < 6; i++)
            await red.PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("noexiste", "0000"));

        await using var db = servicio.Base();
        var renglon = Assert.Single(await db.Bitacora.AsNoTracking().Where(b => b.Detalle.Contains("192.168.1.70")).ToListAsync());
        Assert.Equal(zeta, renglon.SucursalId);
    }

    /// <summary>Repetir en esta base lo que se depuró en otra: el renglón va a la sucursal de esta instalación, no a la primera.</summary>
    [Fact]
    public async Task La_depuracion_repetida_se_anota_en_la_sucursal_de_esta_instalacion()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var zeta = await ZetaAsync(servicio, estaEsZeta: true);
        await using (var db = servicio.Base())
        {
            var producto = new Producto { Nombre = "Pluma fuente vieja", DepartamentoId = await db.Departamentos.Select(d => d.Id).FirstAsync() };
            var variante = new Variante { ProductoId = producto.Id, UnidadBase = UnidadBase.Pieza };
            db.AddRange(producto, variante, new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", EsBase = true },
                new Precio { VarianteId = variante.Id, PrecioCentavos = 1800 },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "90003", IdNuevo = variante.Id });
            await db.SaveChangesAsync();
        }

        await using (var db = servicio.Base())
        {
            var (aplicadas, _) = await new RegistroDepuracion(db).RepetirAsync(
                [new DecisionDepuracion { Tipo = TipoDecisionDepuracion.DarDeBaja, OrigenEleventa = "90003", Descripcion = "pluma", FechaUtc = DateTime.UtcNow }]);
            Assert.Equal(1, aplicadas);
        }
        await using (var db = servicio.Base())
        {
            var renglon = await db.Bitacora.AsNoTracking().SingleAsync(b => b.Detalle.StartsWith("Depuración:"));
            Assert.Equal(zeta, renglon.SucursalId);
        }
    }

    /// <summary>
    /// Sin la fila y con dos sucursales (lo que el arranque avisa): las cajas salen como siempre, y el alta primero identifica a quien
    /// llama, en lugar de contestar que no se sabe de qué sucursal es.
    /// </summary>
    [Fact]
    public async Task Sin_la_fila_y_con_dos_sucursales_el_alta_identifica_igual()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        await ZetaAsync(servicio, estaEsZeta: false);
        var http = servicio.Fabrica.CreateClient();

        var cajas = await http.GetAsync("api/cajas");
        var malo = await http.PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("dueno", "0000"));
        var bueno = await http.PostAsJsonAsync("api/alta/opciones", new SolicitudCredenciales("dueno", "3333"));

        Assert.Equal(HttpStatusCode.OK, cajas.StatusCode);
        Assert.Equal("Usuario o PIN incorrecto.", (await malo.Content.ReadFromJsonAsync<ErrorDto>())!.Mensaje);
        Assert.Equal(HttpStatusCode.OK, bueno.StatusCode);
        Assert.Equal(2, (await bueno.Content.ReadFromJsonAsync<List<SucursalAltaDto>>())!.Count);
        await using var db = servicio.Base();
        Assert.Null(await IdentidadDeLaInstalacion.SucursalAsync(db));
    }
}
