using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Documentos;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Inventario › «Recibir con factura» (2026-11-27; docs/recibir-con-factura.md): la mercancía de un proveedor se recibe con el XML de
/// su factura, como un traspaso con su archivo. Todo lo decide <see cref="RegistroFacturas"/>, con los permisos de quien entró. En
/// el piloto con eleventa es solo el documento: no mueve existencias. Al cargar el XML, los cargos que se reparten en el costo
/// salen de la configuración de esta PC (<see cref="CargosDeLaPc"/>).
/// </summary>
public static class ApiFacturas
{
    /// <summary>
    /// Los cargos de un proveedor que se reparten en el costo de los productos (servicio.json, «Recibir:CargosQueSeReparten»: el
    /// concepto y su porcentaje de siempre; <see cref="CargosQueSeReparten"/>). Se leen en cada carga, con lo que haya en ese momento; servicio.json
    /// se lee al arrancar (<see cref="ConfiguracionDeLaPc"/>), así que cambiarlos ahí pide reiniciar el servicio. Los que no dicen el
    /// concepto no cuentan.
    /// </summary>
    internal static IReadOnlyList<CargoQueSeReparte> CargosDeLaPc(IConfiguration configuracion) =>
        (configuracion.GetSection(CargosQueSeReparten.Seccion).Get<List<CargoQueSeReparte>>() ?? [])
            .Where(c => !string.IsNullOrWhiteSpace(c.Concepto)).ToList();

    /// <summary>Lo más que ocupa la solicitud de cargar: el documento más grande que se acepta, en base64, y lo demás.</summary>
    internal const int CuerpoMaximo = (LectorDocumentos.BytesMaximos + 2) / 3 * 4 + 16 * 1024;

    public static void MapearApiFacturas(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();

        api.MapGet("/sucursales/{sucursalId:guid}/facturas", (Guid sucursalId, Guid usuarioId, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroFacturas(db, eleventa.Activo, eleventa.Escribir).ListaAsync(sucursalId, usuarioId));

        api.MapGet("/sucursales/{sucursalId:guid}/facturas/{id:guid}", (Guid sucursalId, Guid id, Guid usuarioId, PosDbContext db, OpcionesEleventa eleventa) =>
            new RegistroFacturas(db, eleventa.Activo, eleventa.Escribir).VerAsync(id, sucursalId, usuarioId));

        api.MapPost("/facturas", (SolicitudImportarFactura s, PosDbContext db, OpcionesEleventa eleventa, IConfiguration configuracion) =>
                new RegistroFacturas(db, eleventa.Activo, eleventa.Escribir, CargosDeLaPc(configuracion)).ImportarAsync(s))
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(CuerpoMaximo))
            .RecorreElInterruptor();

        // Lo que se revisó: guardarlo, dejarlo marcado para revisión o recibirla (entra la mercancía).
        api.MapPost("/facturas/{id:guid}/recibir", async (Guid id, SolicitudRecibirFactura s, PosDbContext db, OpcionesEleventa eleventa, EnvioVentasEleventa envios) =>
        {
            var factura = await new RegistroFacturas(db, eleventa.Activo, eleventa.Escribir).RecibirAsync(id, s);
            envios.Despertar();
            return factura;
        })
            .RecorreElInterruptor();

        api.MapPost("/facturas/{id:guid}/descartar", async (Guid id, SolicitudDeFactura s, PosDbContext db) =>
        {
            await new RegistroFacturas(db).DescartarAsync(id, s);
            return Results.NoContent();
        });

        app.MapearApiSoloEmparejar();
    }
}
