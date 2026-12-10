using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// La copia de la caja sin conexión (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 4, y la respuesta 3 del dueño): la de
/// una caja que no es la principal va sin el hash del PIN de quien administra, y la caja solo decide sin conexión quién entra o autoriza
/// con una copia que firmó la caja principal (A9-06), de no más de 7 días.
/// </summary>
public sealed class CopiaFirmadaTests : IAsyncLifetime
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-firma-{Guid.NewGuid():N}.db");
    private ServicioDePrueba _servicio = null!;
    private Guid _sucursal;

    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync();
        await using var db = _servicio.Base();
        _sucursal = (await db.Sucursales.FirstAsync()).Id;
    }

    public async Task DisposeAsync()
    {
        await _servicio.DisposeAsync();
        ArchivosDePrueba.BorrarBase(_baseLocal);
    }

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private HttpClient Con(string? llave)
    {
        var http = _servicio.Fabrica.CreateClient();
        if (llave is not null)
            http.DefaultRequestHeaders.Add(ClienteCaja.EncabezadoLlave, llave);
        return http;
    }

    private async Task<AltaCajaDto> CajaAsync() => await Leer<AltaCajaDto>(await Con(null).PostAsJsonAsync("api/alta?tipo=caja",
        new SolicitudAltaCaja("dueno", "3333", _sucursal, null, "Caja Q", "Q", "PC-Q")));

    [Fact]
    public async Task La_copia_de_otra_caja_va_sin_el_pin_de_quien_administra_y_su_firma_cuadra()
    {
        var alta = await CajaAsync();
        var copia = await Leer<PaqueteContingenciaDto>(await Con(alta.Llave).GetAsync($"api/cajas/{alta.Caja.Id}/paquete"));

        Assert.Equal("", copia.Usuarios.Single(u => u.Usuario == "dueno").PinHash);
        Assert.NotEqual("", copia.Usuarios.Single(u => u.Usuario == "cajero").PinHash);
        // La principal, en cambio, sí lo lleva (no trabaja sin conexión, y ahí se pone el PIN nuevo).
        var principal = (await Con(null).GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.Single(c => c.Serie == "");
        var dePrincipal = await Leer<PaqueteContingenciaDto>(await Con(null).GetAsync($"api/cajas/{principal.Id}/paquete"));
        Assert.NotEqual("", dePrincipal.Usuarios.Single(u => u.Usuario == "dueno").PinHash);

        var firma = await Leer<FirmaDeLaCopiaDto>(await Con(alta.Llave).GetAsync(FirmaDeLaCopia.Ruta(alta.Caja.Id)));

        Assert.Equal(alta.Caja.Id, firma.CajaId);
        Assert.Equal(copia.Base, firma.Base);
        Assert.Equal(FirmaDeLaCopia.Huella(copia.Usuarios, copia.Permisos!), firma.Huella);
        Assert.True(Descubrimiento.FirmaValida(alta.LlaveDelServicio, FirmaDeLaCopia.Mensaje(firma.CajaId, firma.Base, firma.FechaUtc, firma.Huella), firma.Firma));
        // Con otra huella (una copia cambiada) no vale, y no es la de la identidad: cada firma lleva su prefijo.
        Assert.False(Descubrimiento.FirmaValida(alta.LlaveDelServicio, FirmaDeLaCopia.Mensaje(firma.CajaId, firma.Base, firma.FechaUtc, "otra"), firma.Firma));
        // La de otra caja no se pide con esta llave.
        Assert.Equal(HttpStatusCode.Forbidden, (await Con(alta.Llave).GetAsync(FirmaDeLaCopia.Ruta(principal.Id))).StatusCode);
    }

    [Fact]
    public async Task Sin_conexion_solo_se_decide_con_la_copia_firmada_y_de_menos_de_7_dias()
    {
        var alta = await CajaAsync();
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        ConexionCaja Conexion() => new()
        {
            Servicio = new Uri("http://192.0.2.10:5080/"), CajaId = alta.Caja.Id, Llave = alta.Llave, LlaveDelServicio = alta.LlaveDelServicio,
            LlaveNueva = true, YaHabloTls = true,
        };
        var red = new RedDePrueba(_servicio.Fabrica.Server.CreateHandler());
        var conexion = Conexion();
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), new HttpClient(red), conexion, reloj);
        await contingencia.LatidoAsync();
        Assert.NotNull(contingencia.Paquete);
        Assert.True(red.Cuantas("/" + FirmaDeLaCopia.Ruta(alta.Caja.Id)) > 0, string.Join(", ", red.Pedidas));
        Assert.Null(contingencia.CopiaSinFirma);

        // Sin conexión: el cajero entra con la copia; quien administra, no (su PIN no viene en ella).
        red.Caida = true;
        await contingencia.LatidoAsync();
        Assert.False(contingencia.ServidorResponde);
        Assert.Equal("Cajero de prueba", contingencia.Entrar("cajero", "1111").Nombre);
        Assert.Equal(PinDeQuienAdministra.SinConexionNo, Assert.Throws<InvalidOperationException>(() => contingencia.Entrar("dueno", "3333")).Message);

        // Pasados 7 días sin la caja principal, sigue vendiendo, pero sin conexión ya no entra nadie nuevo.
        reloj.Avanzar(TimeSpan.FromDays(7.1));
        Assert.Contains("más de 7 días", contingencia.CopiaSinFirma);
        Assert.Equal(contingencia.CopiaSinFirma, Assert.Throws<InvalidOperationException>(() => contingencia.Entrar("cajero", "1111")).Message);
        contingencia.Cerrar();

        // Alguien cambia la firma guardada (o la copia): no cuadra, y sin conexión no entra nadie.
        var almacen = new AlmacenLocal(_baseLocal);
        var guardada = almacen.Leer<FirmaDeLaCopiaDto>(Contingencia.ClaveFirma)!;
        await almacen.EscribirAsync(l => l.Guardar(Contingencia.ClaveFirma, guardada with { FechaUtc = guardada.FechaUtc.AddDays(30) }), "la prueba");
        var cambiada = new Contingencia(almacen, new HttpClient(red), Conexion(), new RelojDePrueba(DateTime.UtcNow));
        await cambiada.LatidoAsync();
        Assert.Contains("no cuadra", cambiada.CopiaSinFirma);
        Assert.Throws<InvalidOperationException>(() => cambiada.Entrar("cajero", "1111"));

        // Al volver la conexión, la pide otra vez y todo sigue.
        red.Caida = false;
        await cambiada.LatidoAsync();
        Assert.Null(cambiada.CopiaSinFirma);
        cambiada.Cerrar();
    }
}
