using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using PapeleriaPos.Impresion;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Interfaz.Componentes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Interfaz;

/// <summary>
/// Con el teclado, sin navegador (auditoría 2, ola 2, grupo 2C): «Rechazar» una transferencia pide un segundo paso y deja el cursor en «No»
/// (A13-05), y devolver un ticket cuya transferencia sigue por verificar pide la autorización de quien verifica transferencias, sin ofrecer a
/// quien no las verifica (D4).
/// </summary>
public sealed class DevolverYVerificarConTecladoTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private sealed record Caja(ClienteCaja Cliente, CajaDto Datos, ServiceProvider Servicios, PaginaQueContesta Pagina, HttpClient Http);

    private async Task<Caja> PrepararAsync()
    {
        var conexion = new ConexionCaja { Servicio = new Uri("http://localhost/") };
        var cliente = new ClienteCaja(new HttpClient(servicio.Fabrica.Server.CreateHandler()), conexion);
        var caja = (await cliente.CajasAsync()).Single();
        conexion.CajaId = caja.Id;
        var pagina = new PaginaQueContesta();
        var servicios = new ServiceCollection()
            .AddSingleton(conexion)
            .AddSingleton(cliente)
            .AddSingleton<IImpresora>(new SinImpresora())
            .AddSingleton<IJSRuntime>(pagina)
            .AddScoped<ModuloCaja>()
            .BuildServiceProvider();
        return new Caja(cliente, caja, servicios, pagina, servicio.Fabrica.CreateClient());
    }

    /// <summary>Una venta por transferencia, por verificar, con una referencia que solo ella tiene.</summary>
    private static async Task<(TicketDto Ticket, TransferenciaDto Transferencia)> VenderPorTransferenciaAsync(Caja c, long monto)
    {
        var dueno = await c.Cliente.EntrarAsync("dueno", "3333");
        var turno = await c.Cliente.TurnoAsync(c.Datos.Id) ?? await c.Cliente.AbrirTurnoAsync(c.Datos.Id, dueno.UsuarioId, 50000);
        var referencia = $"REF-{Guid.NewGuid():N}"[..14];
        var cobro = await c.Http.PostAsJsonAsync("api/ventas", new SolicitudCobro(c.Datos.Id, turno.Id, turno.CajeroId,
            [new LineaSolicitada(null, null, 1000, "Recuerdo", monto)], [new CobroSolicitado(FormaPago.Transferencia, monto, referencia)]));
        Assert.True(cobro.IsSuccessStatusCode, await cobro.Content.ReadAsStringAsync());
        var ticket = (await cobro.Content.ReadFromJsonAsync<TicketDto>())!;
        return (ticket, (await c.Cliente.TransferenciasAsync(c.Datos.SucursalId)).Single(t => t.Referencia == referencia));
    }

    private async Task<Verificacion> VerificacionAsync(Guid cobroId)
    {
        await using var db = servicio.Base();
        return (await db.Cobros.SingleAsync(x => x.Id == cobroId)).Verificacion;
    }

    /// <summary>
    /// «Rechazar» no rechaza: pregunta, y el cursor queda en «No», así que un Enter de más no le vuelve a cargar nada a nadie. «No» la deja
    /// como estaba, con el cursor de vuelta en «Rechazar»; «Sí, rechazarla» la rechaza.
    /// </summary>
    [Fact]
    public async Task Rechazar_pide_un_segundo_paso_y_el_cursor_queda_en_No()
    {
        var c = await PrepararAsync();
        var (_, transferencia) = await VenderPorTransferenciaAsync(c, 51000);
        var dueno = await c.Cliente.EntrarAsync("dueno", "3333");
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<VerificarTransferencias>(new() { [nameof(VerificarTransferencias.Caja)] = c.Datos, [nameof(VerificarTransferencias.Sesion)] = dueno });
        await p.EsperarAsync(t => t.Contains(transferencia.Referencia!), "la transferencia");

        await p.OprimirAsync(await p.PorIdAsync($"rechazar-{transferencia.CobroId}"));
        await p.EsperarAsync(t => t.Contains("¿No llegó?"), "el segundo paso");
        await p.EsperarAsync(t => c.Pagina.Llamadas.Any(l => l.Funcion == "enfocar" && (string?)l.Argumentos![0] == $"#no-rechazar-{transferencia.CobroId}"),
            "el cursor en «No»");
        Assert.Equal(Verificacion.PorVerificar, await VerificacionAsync(transferencia.CobroId));

        await p.OprimirAsync(await p.PorIdAsync($"no-rechazar-{transferencia.CobroId}"));
        await p.EsperarAsync(t => !t.Contains("¿No llegó?"), "de vuelta a «Llegó» y «Rechazar»");
        // El «No» ya no está: el cursor regresa a «Rechazar» de esa fila, no se queda en nada.
        await p.EsperarAsync(t => c.Pagina.Llamadas.Any(l => l.Funcion == "enfocar" && (string?)l.Argumentos![0] == $"#rechazar-{transferencia.CobroId}"),
            "el cursor de vuelta en «Rechazar»");
        Assert.Equal(Verificacion.PorVerificar, await VerificacionAsync(transferencia.CobroId));

        await p.OprimirAsync(await p.PorIdAsync($"rechazar-{transferencia.CobroId}"));
        await p.OprimirAsync(await p.PorIdAsync($"si-rechazar-{transferencia.CobroId}"));
        await p.EsperarAsync(t => t.Contains("Rechazada"), "ya rechazada");
        Assert.Equal(Verificacion.Rechazada, await VerificacionAsync(transferencia.CobroId));
        Assert.Empty(p.Errores);
    }

    /// <summary>
    /// La cajera devuelve un ticket cuya transferencia sigue por verificar, solo con el teclado: la ventana lo dice antes, pide la
    /// autorización (aunque cabe en su tope) y solo ofrece a quien verifica transferencias. Con el PIN y Enter queda hecha, sin sacar efectivo.
    /// </summary>
    [Fact]
    public async Task Devolver_una_transferencia_por_verificar_con_el_teclado_lo_autoriza_quien_verifica()
    {
        var c = await PrepararAsync();
        // Una encargada que autoriza devoluciones pero no verifica transferencias: no se le ofrece.
        await using (var db = servicio.Base())
        {
            var auxiliar = new Usuario { Nombre = "Auxiliar de prueba", NombreUsuario = "auxiliar", Rol = Rol.Encargado };
            auxiliar.EstablecerPin("5555");
            db.Usuarios.Add(auxiliar);
            var encargado = await db.Usuarios.SingleAsync(u => u.NombreUsuario == "encargado");
            foreach (var permiso in await db.PermisosUsuario.AsNoTracking().Where(x => x.UsuarioId == encargado.Id).ToListAsync())
                db.PermisosUsuario.Add(new PermisoUsuario
                {
                    UsuarioId = auxiliar.Id, Accion = permiso.Accion, UmbralCentavos = permiso.UmbralCentavos, PideMotivo = permiso.PideMotivo,
                    Nivel = permiso.Accion == AccionControlada.VerificarTransferencia ? NivelPermiso.NoPermitido : permiso.Nivel,
                });
            await db.SaveChangesAsync();
        }
        var (ticket, transferencia) = await VenderPorTransferenciaAsync(c, 5200);
        var cajero = await c.Cliente.EntrarAsync("cajero", "1111");
        Assert.Contains(cajero.Permiso(AccionControlada.Devolucion)!.Autorizan, q => q.Usuario == "auxiliar");
        ComprobanteDevolucionDto? comprobante = null;
        await using var p = new PantallaSinNavegador(c.Servicios);
        await p.AbrirAsync<DevolverCancelar>(new()
        {
            [nameof(DevolverCancelar.Caja)] = c.Datos, [nameof(DevolverCancelar.Sesion)] = cajero, [nameof(DevolverCancelar.FolioInicial)] = ticket.Folio,
            [nameof(DevolverCancelar.AlTerminar)] = EventCallback.Factory.Create<ComprobanteDevolucionDto>(this, x => comprobante = x),
        });
        await p.EsperarAsync(t => t.Contains("lo autoriza quien verifica transferencias"), "el aviso de la transferencia");

        var (_, elementos) = await p.LeerAsync();
        var cantidad = elementos.Single(e => e.Clase == "cantidad-devolver");
        await p.DispararAsync(cantidad, "onchange", new ChangeEventArgs { Value = "1" });
        var motivo = (await p.LeerAsync()).Elementos.Single(e => e.Clase == "motivo-devolver");
        await p.DispararAsync(motivo, "oninput", new ChangeEventArgs { Value = "No le sirvió" });
        await p.DispararAsync(motivo, "onkeydown", new KeyboardEventArgs { Key = "Enter" });

        await p.EsperarAsync(t => t.Contains("Lo autoriza"), "la autorización");
        var texto = await p.TextoAsync();
        Assert.DoesNotContain("Auxiliar de prueba", texto);
        await p.EscribirAsync("autoriza-pin", "2222");
        await p.TeclaAsync("autoriza-pin", "Enter");
        await p.EsperarAsync(_ => comprobante is not null, "la devolución hecha");

        Assert.Equal((0L, 5200L), (comprobante!.ReembolsoEfectivoCentavos, comprobante.CobradoSinEfectivoCentavos));
        Assert.Contains("se regresan por transferencia", DevolverCancelar.Resumen(comprobante));
        Assert.Empty(p.Errores);
        await using var lectura = servicio.Base();
        var devolucion = await lectura.Devoluciones.SingleAsync(d => d.VentaId == ticket.VentaId);
        var encargadoId = await lectura.Usuarios.Where(u => u.NombreUsuario == "encargado").Select(u => u.Id).SingleAsync();
        Assert.Equal(encargadoId, devolucion.AutorizoId);
        Assert.Equal(Verificacion.PorVerificar, await VerificacionAsync(transferencia.CobroId));
    }
}
