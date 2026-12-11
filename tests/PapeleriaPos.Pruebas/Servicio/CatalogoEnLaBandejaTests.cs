using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las guardas de la bandeja para el catálogo (central-catalogo-unico.md, paso A3; terminar el puente, sección 5), sin Firebird: con el
/// POS mandando, lo que se guarda entra a la bandeja en el mismo guardado; sin la opción de la PC (<c>Eleventa:CatalogoDesdeElPos</c>,
/// apagada de fábrica) o mientras falte algo para encender (<see cref="RequisitosDelCatalogo"/>), ahí espera con su porqué y no se le
/// escribe nada a eleventa. Con las dos, se intenta.
/// </summary>
public sealed class CatalogoEnLaBandejaTests
{
    /// <summary>Con el POS mandando, se guarda un precio y se piden unas vueltas: cómo quedó su envío.</summary>
    private static async Task<EnvioAEleventa> UnCambioAsync(bool opcion, bool sinRequisitos)
    {
        var ajustes = Ajustes().Append(("Eleventa:CatalogoDesdeElPos", opcion ? "true" : "false")).ToArray();
        await using var servicio = await ServicioDePrueba.CrearAsync(s =>
        {
            s.AddSingleton(new RequisitosDelCatalogo(sinRequisitos ? [] : ["Algo por hacer antes de encender"]));
        }, ajustes);
        await PrenderAsync(servicio);
        var variante = await UnPrecioAsync(servicio);
        var http = servicio.Fabrica.CreateClient();
        // Unas vueltas pedidas: si se va a intentar, se intenta en la primera.
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            await Task.Delay(500);
            await using var db = servicio.Base();
            var envio = await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == variante);
            if (envio.Intentos > 0 || envio.Error is not null)
                return envio;
        }
        await using var lectura = servicio.Base();
        return await lectura.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == variante);
    }

    /// <summary>La sucursal de la instalación, con el POS mandando en el catálogo (prendido a mano en la base).</summary>
    private static async Task PrenderAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        if (await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursal) is { } ya)
            ya.ElPosMandaEnElCatalogo = true;
        else
            db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal, ElPosMandaEnElCatalogo = true });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Un cambio de precio de una variante de mercancía del catálogo sembrado, que eleventa ya tiene (su emparejado va en el mismo guardado):
    /// entra a la bandeja al guardarse.
    /// </summary>
    private static async Task<Guid> UnPrecioAsync(ServicioDePrueba servicio)
    {
        await using var db = servicio.Base();
        var precio = await db.Precios.Where(p => p.SucursalId == null && p.PresentacionId == null
                && db.Variantes.Any(v => v.Id == p.VarianteId && db.Productos.Any(x => x.Id == v.ProductoId && x.Tipo == PapeleriaPos.Nucleo.Catalogo.TipoProducto.Mercancia)))
            .OrderBy(p => p.Id).FirstAsync();
        if (!await db.MapeosImportacion.AnyAsync(m => m.Origen == "eleventa" && m.Entidad == "Variante" && m.IdNuevo == precio.VarianteId))
            db.MapeosImportacion.Add(new PapeleriaPos.Nucleo.Importacion.MapeoImportacion
            {
                Origen = "eleventa", Entidad = "Variante", IdOrigen = Random.Shared.Next(900_000, 999_999).ToString(), IdNuevo = precio.VarianteId,
            });
        precio.PrecioCentavos += 100;
        await db.SaveChangesAsync();
        return precio.VarianteId;
    }

    [Fact]
    public async Task Sin_la_opcion_de_la_pc_lo_del_catalogo_espera_en_la_bandeja()
    {
        var envio = await UnCambioAsync(opcion: false, sinRequisitos: true);

        Assert.Equal((EstadoEnvioEleventa.Pendiente, 0, CatalogoParaEleventa.SinLaOpcion), (envio.Estado, envio.Intentos, envio.Error));
    }

    [Fact]
    public async Task Prendido_pero_sin_la_opcion_de_la_pc_lo_dice_un_aviso_propio()
    {
        var ajustes = Ajustes().Append(("Eleventa:CatalogoDesdeElPos", "false")).ToArray();
        await using var servicio = await ServicioDePrueba.CrearAsync(s => s.AddSingleton(new RequisitosDelCatalogo([])), ajustes);
        await PrenderAsync(servicio);
        Guid sucursal;
        await using (var db = servicio.Base())
            sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
        var http = servicio.Fabrica.CreateClient();
        var hay = false;
        for (var vuelta = 0; vuelta < 10 && !hay; vuelta++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            await Task.Delay(500);
            await using var db = servicio.Base();
            hay = await db.Avisos.AnyAsync(a => a.SucursalId == sucursal && a.Clave == CatalogoParaEleventa.ClaveSinLaOpcion && a.RetiradoUtc == null);
        }
        Assert.True(hay, "sin el aviso de que el catálogo no llega a eleventa");
    }

    [Fact]
    public async Task Mientras_falte_algo_para_encender_lo_del_catalogo_espera_en_la_bandeja()
    {
        var envio = await UnCambioAsync(opcion: true, sinRequisitos: false);

        Assert.Equal((EstadoEnvioEleventa.Pendiente, 0, CatalogoParaEleventa.SinLaOpcion), (envio.Estado, envio.Intentos, envio.Error));
    }

    [Fact]
    public async Task Con_la_opcion_y_sin_nada_pendiente_lo_del_catalogo_se_intenta()
    {
        // Eleventa no contesta en la prueba (el puerto 1): se intenta y falla por la red.
        var envio = await UnCambioAsync(opcion: true, sinRequisitos: true);

        Assert.True(envio.Intentos > 0, "lo del catálogo no se intentó");
        Assert.NotEqual(CatalogoParaEleventa.SinLaOpcion, envio.Error);
    }

    [Fact]
    public void De_fabrica_la_opcion_esta_apagada_y_ya_no_falta_nada_para_encender()
    {
        Assert.False(new OpcionesEleventa().CatalogoDesdeElPos);
        // Desde R2 la mercancía se recibe en el POS («Recibir mercancía en el POS»): ya no falta nada. La opción de la PC sigue apagada.
        Assert.Empty(RequisitosDelCatalogo.DelCodigo.Faltan);
    }

    [Fact]
    public async Task Sin_red_el_catalogo_no_hace_que_el_cobro_deje_de_esperar_a_eleventa()
    {
        // Eleventa no contesta (el puerto 1): lo del catálogo falla por la red.
        var ajustes = Ajustes().Append(("Eleventa:CatalogoDesdeElPos", "true")).ToArray();
        await using var servicio = await ServicioDePrueba.CrearAsync(s => s.AddSingleton(new RequisitosDelCatalogo([])), ajustes);
        await PrenderAsync(servicio);
        await UnPrecioAsync(servicio);
        var http = servicio.Fabrica.CreateClient();
        // Hasta tres minutos (con las dos suites a la vez, una vuelta puede tardar).
        var (intento, limite) = (false, DateTime.UtcNow.AddMinutes(3));
        while (!intento && DateTime.UtcNow < limite)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            await Task.Delay(1000);
            await using var db = servicio.Base();
            intento = await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.Intentos > 0);
        }

        Assert.True(intento, "lo del catálogo no se intentó");
        // Con el intento completo: lo que deja la falla de red se anota al final del intento.
        Assert.Equal(default, await SinIntentoAMediasAsync(servicio.Fabrica.Services,
            () => Task.FromResult(servicio.Fabrica.Services.GetRequiredService<EnvioVentasEleventa>().SinRedHastaUtc)));
    }
}
