using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// «¿Quién atiende?» cuando la caja principal ya no conoce esta PC (<c>caja-sin-alta</c>; revisión del #365, P1). La ventana de Windows abre
/// las fichas con su copia y la caja principal las pone al día después (EntradaConLaCopiaTests): ahí, o al entrar con el PIN, llega la
/// respuesta. En la ventana que se da de alta, las fichas llevan al alta (no hay nadie en la caja); en la que no (el navegador), todo
/// sigue como antes. Lo de punta a punta, después de restaurar un respaldo, está en RestaurarConSesionTests.
/// </summary>
public sealed class FichasSinAltaTests : IDisposable
{
    private readonly string _baseLocal = Path.Combine(Path.GetTempPath(), $"caja-fichas-sin-alta-{Guid.NewGuid():N}.db");

    public void Dispose() => ArchivosDePrueba.BorrarBase(_baseLocal);

    /// <summary>Lo que contesta la caja principal a una llave que no conoce (SeguridadCajas).</summary>
    private const string SinAltaDelServicio = "Esta PC no está dada de alta como caja: el dueño la da de alta con su PIN.";

    /// <summary>
    /// La caja principal en su misma PC, dada de alta ahí, con la dirección de esta PC (como PinParaSeguirTests): así el servicio revisa la
    /// llave. Es otro servidor sobre la misma base.
    /// </summary>
    private static async Task<(WebApplicationFactory<Program> Red, CajaDto Caja, ConexionCaja Conexion)> PrincipalAsync(ServicioDePrueba servicio)
    {
        var red = servicio.ConDirecciones();
        var caja = (await red.DesdeEstaPc().GetFromJsonAsync<List<CajaDto>>("api/cajas"))!.First(c => c.Serie == "");
        var alta = await red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", caja.SucursalId, caja.Id, null, null, "PC-PRINCIPAL"));
        Assert.True(alta.IsSuccessStatusCode, await alta.Content.ReadAsStringAsync());
        var llave = (await alta.Content.ReadFromJsonAsync<AltaCajaDto>())!.Llave;
        return (red, caja, new ConexionCaja { Servicio = new Uri("http://localhost:5080/"), CajaId = caja.Id, Llave = llave, PideAlta = true });
    }

    /// <summary>
    /// La caja principal deja de conocer esta PC, como al arrancar con un respaldo de antes del cambio de llaves: su caja sin equipo, y las
    /// llaves que tenía en memoria, olvidadas (como al quitar una caja).
    /// </summary>
    private static async Task QuitarEstaPcAsync(ServicioDePrueba servicio, WebApplicationFactory<Program> red, Guid cajaId)
    {
        await using (var db = servicio.Base())
        {
            (await db.Cajas.SingleAsync(c => c.Id == cajaId)).QuitarEquipo();
            await db.SaveChangesAsync();
        }
        red.Services.GetRequiredService<LlavesDeCajas>().Olvidar();
    }

    private static ServiceProvider Servicios(ConexionCaja conexion, ClienteCaja cliente, Contingencia? contingencia)
    {
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(new PaginaQueContesta())
            .AddScoped<ModuloCaja>();
        if (contingencia is not null)
            servicios.AddSingleton(contingencia);
        return servicios.BuildServiceProvider();
    }

    /// <summary>Las fichas, con «al alta» (la ventana de Windows) o sin él (el navegador); lo que se pidió al alta, en <paramref name="alAlta"/>.</summary>
    private static Task AbrirAsync(PantallaSinNavegador pantalla, CajaDto caja, TaskCompletionSource<string>? alAlta)
    {
        var parametros = new Dictionary<string, object?> { [nameof(Entrada.Caja)] = caja };
        if (alAlta is not null)
            parametros[nameof(Entrada.AlSinAlta)] = new EventCallback<string>(null, (Action<string>)(porque => alAlta.TrySetResult(porque)));
        return pantalla.AbrirAsync<Entrada>(parametros);
    }

    private static async Task EntrarComoCajeroAsync(PantallaSinNavegador pantalla)
    {
        await pantalla.OprimirAsync(await pantalla.ElementoAsync(e => e.Clase?.Contains("ficha-entrada") == true && e.Texto.Contains("Cajero de prueba"), "su ficha"));
        foreach (var cifra in "1111")
            await pantalla.OprimirAsync(await pantalla.ElementoAsync(
                e => e.Etiqueta == "button" && PantallaSinNavegador.Limpio(e.Texto) == cifra.ToString(), $"la cifra {cifra}"));
    }

    /// <summary>Con la copia: las fichas salen de ella, y al ponerlas al día la caja principal contesta caja-sin-alta. Van al alta.</summary>
    [Fact]
    public async Task Con_la_copia_al_ponerse_al_dia_las_fichas_llevan_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PrincipalAsync(servicio);
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), red.DesdeEstaPc(), conexion);
        try
        {
            await contingencia.LatidoAsync();
            var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion, contingencia);
            Assert.NotNull(cliente.FichasDeLaCopia(caja.Id));
            await QuitarEstaPcAsync(servicio, red, caja.Id);

            var alAlta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var servicios = Servicios(conexion, cliente, contingencia);
            await using var pantalla = new PantallaSinNavegador(servicios);
            await AbrirAsync(pantalla, caja, alAlta);
            Assert.Equal(SinAltaDelServicio, await alAlta.Task.WaitAsync(TimeSpan.FromSeconds(20)));
            Assert.Empty(pantalla.Errores);
        }
        finally
        {
            contingencia.Cerrar();
        }
    }

    /// <summary>Las fichas ya del servicio; la caja principal deja de conocer esta PC y alguien entra con su PIN: va al alta.</summary>
    [Fact]
    public async Task Al_entrar_con_el_pin_las_fichas_llevan_al_alta()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PrincipalAsync(servicio);
        var alAlta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var servicios = Servicios(conexion, new ClienteCaja(red.DesdeEstaPc(), conexion), null);
        await using var pantalla = new PantallaSinNavegador(servicios);
        await AbrirAsync(pantalla, caja, alAlta);
        await pantalla.EsperarAsync(t => t.Contains("Cajero de prueba"), "las fichas");
        Assert.False(alAlta.Task.IsCompleted);

        await QuitarEstaPcAsync(servicio, red, caja.Id);
        await EntrarComoCajeroAsync(pantalla);
        Assert.Equal(SinAltaDelServicio, await alAlta.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Empty(pantalla.Errores);
    }

    /// <summary>Sin «al alta» (el navegador), como antes: las fichas de la copia se quedan, y al entrar se dice lo que contestó, bajo el PIN.</summary>
    [Fact]
    public async Task Sin_alta_en_la_ventana_las_fichas_de_la_copia_se_quedan_y_lo_dicen_al_entrar()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (red, caja, conexion) = await PrincipalAsync(servicio);
        var contingencia = new Contingencia(new AlmacenLocal(_baseLocal), red.DesdeEstaPc(), conexion);
        try
        {
            await contingencia.LatidoAsync();
            var cliente = new ClienteCaja(red.DesdeEstaPc(), conexion, contingencia);
            await QuitarEstaPcAsync(servicio, red, caja.Id);
            await using var servicios = Servicios(conexion, cliente, contingencia);
            await using var pantalla = new PantallaSinNavegador(servicios);
            await AbrirAsync(pantalla, caja, alAlta: null);
            await pantalla.EsperarAsync(t => t.Contains("Cajero de prueba"), "las fichas de la copia");

            await EntrarComoCajeroAsync(pantalla);
            await pantalla.EsperarAsync(t => t.Contains(SinAltaDelServicio), "lo que contestó, bajo el PIN");
            Assert.Contains("Cajero de prueba", await pantalla.TextoAsync());
            Assert.Empty(pantalla.Errores);
        }
        finally
        {
            contingencia.Cerrar();
        }
    }
}
