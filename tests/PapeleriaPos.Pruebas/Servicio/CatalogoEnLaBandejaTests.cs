using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las guardas de la bandeja para el catálogo (central-catalogo-unico.md, paso A3), sin Firebird: aunque la sucursal diga que el POS manda
/// (alguien lo prendió a mano en la base), nada del catálogo entra a la bandeja sin la opción de la PC (<c>Eleventa:CatalogoDesdeElPos</c>,
/// apagada de fábrica) y mientras falte algo para encender (<see cref="RequisitosDelCatalogo"/>). Con las dos, entra.
/// </summary>
public sealed class CatalogoEnLaBandejaTests
{
    private static async Task<int> ProductosEnLaBandejaAsync(bool opcion, bool sinRequisitos)
    {
        var ajustes = Ajustes().Append(("Eleventa:CatalogoDesdeElPos", opcion ? "true" : "false")).ToArray();
        await using var servicio = await ServicioDePrueba.CrearAsync(s =>
        {
            s.AddSingleton(new RequisitosDelCatalogo(sinRequisitos ? [] : ["Algo por hacer antes de encender"]));
        }, ajustes);
        await using (var db = servicio.Base())
        {
            var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
            if (await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursal) is { } ya)
                ya.ElPosMandaEnElCatalogo = true;
            else
                db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = sucursal, ElPosMandaEnElCatalogo = true });
            await db.SaveChangesAsync();
        }
        var http = servicio.Fabrica.CreateClient();
        // Unas vueltas pedidas (la bandeja pone el catálogo al empezar cada una): si va a entrar, entra en la primera.
        var cuantos = 0;
        for (var vuelta = 0; vuelta < 10 && cuantos == 0; vuelta++)
        {
            Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("api/eleventa/enviar", null)).StatusCode);
            await Task.Delay(500);
            await using var db = servicio.Base();
            cuantos = await db.EnviosAEleventa.CountAsync(e => e.Tipo == TipoEnvioEleventa.Producto);
        }
        return cuantos;
    }

    [Fact]
    public async Task Sin_la_opcion_de_la_pc_no_entra_nada_del_catalogo() => Assert.Equal(0, await ProductosEnLaBandejaAsync(opcion: false, sinRequisitos: true));

    [Fact]
    public async Task Mientras_falte_algo_para_encender_no_entra_nada_del_catalogo() =>
        Assert.Equal(0, await ProductosEnLaBandejaAsync(opcion: true, sinRequisitos: false));

    [Fact]
    public async Task Con_la_opcion_y_sin_nada_pendiente_entra_el_catalogo() => Assert.True(await ProductosEnLaBandejaAsync(opcion: true, sinRequisitos: true) > 0);

    [Fact]
    public void De_fabrica_la_opcion_esta_apagada_y_con_el_a4_ya_no_falta_nada_para_encender()
    {
        Assert.False(new OpcionesEleventa().CatalogoDesdeElPos);
        Assert.Empty(RequisitosDelCatalogo.DelCodigo.Faltan);
    }
}
