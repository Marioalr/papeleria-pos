using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las sesiones en memoria (auditoría 2, 2G, decisión 4), con el reloj fijo: vencen a sus horas, la de una caja es una por llave, y la de
/// quien cambió de PIN en otro proceso (<c>pin-usuario</c>), o entró con un PIN de cajero y ahora administra, se cierra a lo más en 2 minutos. Y el PIN de quien administra (A6-18).
/// </summary>
public sealed class SesionesDeLaTiendaTests(ServicioDePrueba servicio) : IClassFixture<ServicioDePrueba>
{
    private static readonly DateTime Inicio = new(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(SesionesDeLaTienda.Uso.Caja, 16 * 60)]
    [InlineData(SesionesDeLaTienda.Uso.Conteo, 8 * 60)]
    [InlineData(SesionesDeLaTienda.Uso.Guion, 15)]
    public void Cada_una_vence_a_su_hora_sin_vencer_por_no_usarse(SesionesDeLaTienda.Uso uso, int minutos)
    {
        var reloj = new RelojDePrueba(Inicio);
        var sesiones = new SesionesDeLaTienda(reloj);
        var llave = SesionesDeLaTienda.HuellaDeLaLlave("llave-de-prueba-1");
        var sesion = sesiones.Abrir(Guid.NewGuid(), llave, uso, unaPorLlave: false, "hash", pinPorCambiar: false, pinDeQuienAdministra: true);

        reloj.Avanzar(TimeSpan.FromMinutes(minutos) - TimeSpan.FromSeconds(1));
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(sesion, llave).Estado);
        reloj.Avanzar(TimeSpan.FromSeconds(1));
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(sesion, llave).Estado);
    }

    [Fact]
    public void Con_la_llave_de_una_caja_hay_una_y_con_la_de_la_pagina_una_por_circuito()
    {
        var sesiones = new SesionesDeLaTienda(new RelojDePrueba(Inicio));
        var caja = SesionesDeLaTienda.HuellaDeLaLlave("llave-de-prueba-1");
        var pagina = SesionesDeLaTienda.HuellaDeLaLlave("otra-llave-de-prueba");

        var primera = sesiones.Abrir(Guid.NewGuid(), caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, "hash", false, true);
        var segunda = sesiones.Abrir(Guid.NewGuid(), caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, "hash", false, true);
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(primera, caja).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(segunda, caja).Estado);

        var unNavegador = sesiones.Abrir(Guid.NewGuid(), pagina, SesionesDeLaTienda.Uso.Caja, unaPorLlave: false, "hash", false, true);
        var otroNavegador = sesiones.Abrir(Guid.NewGuid(), pagina, SesionesDeLaTienda.Uso.Caja, unaPorLlave: false, "hash", false, true);
        sesiones.Cerrar(unNavegador);
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(unNavegador, pagina).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(otroNavegador, pagina).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.OtraLlave, sesiones.Revisar(otroNavegador, caja).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.Sin, sesiones.Revisar("", caja).Estado);
    }

    [Fact]
    public async Task Un_pin_cambiado_en_otro_proceso_cierra_la_sesion_a_lo_mas_en_dos_minutos()
    {
        var reloj = new RelojDePrueba(Inicio);
        var sesiones = new SesionesDeLaTienda(reloj);
        await using var db = servicio.Base();
        var cajero = await db.Usuarios.SingleAsync(u => u.NombreUsuario == "cajero");
        var llave = SesionesDeLaTienda.HuellaDeLaLlave("llave-de-prueba-1");
        var sesion = sesiones.Abrir(cajero.Id, llave, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, cajero.PinHash, false, pinDeQuienAdministra: false);
        await sesiones.RevisarLosPinAsync(db);

        // Lo cambia pin-usuario (otro proceso): hasta la siguiente lectura sigue; en ella se cierra.
        await db.Usuarios.Where(u => u.Id == cajero.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PinHash, Pin.Hash("7272")));
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await sesiones.RevisarLosPinAsync(db);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(sesion, llave).Estado);
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await sesiones.RevisarLosPinAsync(db);
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(sesion, llave).Estado);
        await db.Usuarios.Where(u => u.Id == cajero.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PinHash, cajero.PinHash));
    }

    [Fact]
    public async Task Un_permiso_de_quien_administra_dado_en_otro_proceso_cierra_la_sesion_del_pin_de_cajero_a_lo_mas_en_dos_minutos()
    {
        var reloj = new RelojDePrueba(Inicio);
        var sesiones = new SesionesDeLaTienda(reloj);
        await using var db = servicio.Base();
        var nuevo = new Usuario { Nombre = "Paco Ascenso", NombreUsuario = "paco-ascenso" };
        nuevo.EstablecerPin("4646");
        db.Usuarios.Add(nuevo);
        await db.SaveChangesAsync();
        var caja = SesionesDeLaTienda.HuellaDeLaLlave("llave-de-prueba-1");
        var otra = SesionesDeLaTienda.HuellaDeLaLlave("otra-llave-de-prueba");
        var conPinDeCajero = sesiones.Abrir(nuevo.Id, caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, nuevo.PinHash, false, pinDeQuienAdministra: false);
        var conPinDeSeis = sesiones.Abrir(nuevo.Id, otra, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, nuevo.PinHash, false, pinDeQuienAdministra: true);
        await sesiones.RevisarLosPinAsync(db);

        // Le dan «Configuración de la tienda» en otro proceso (el central): hasta la siguiente lectura sigue; en ella se cierra la del PIN
        // de cajero, y la que ya entró con el de quien administra, no.
        db.PermisosUsuario.Add(new PapeleriaPos.Nucleo.Control.PermisoUsuario
        {
            UsuarioId = nuevo.Id, Accion = PapeleriaPos.Nucleo.Control.AccionControlada.ConfigurarTienda,
            Nivel = PapeleriaPos.Nucleo.Control.NivelPermiso.Permitido,
        });
        await db.SaveChangesAsync();
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await sesiones.RevisarLosPinAsync(db);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(conPinDeCajero, caja).Estado);
        reloj.Avanzar(TimeSpan.FromMinutes(1));
        await sesiones.RevisarLosPinAsync(db);
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(conPinDeCajero, caja).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(conPinDeSeis, otra).Estado);
    }

    [Fact]
    public async Task PinPuesto_con_pin_de_cajero_no_marca_como_admin_y_se_cierra_al_ascender()
    {
        var reloj = new RelojDePrueba(Inicio);
        var sesiones = new SesionesDeLaTienda(reloj);
        await using var db = servicio.Base();
        var nuevo = new Usuario { Nombre = "Lola Ascenso", NombreUsuario = "lola-ascenso" };
        nuevo.EstablecerPin("4646");
        db.Usuarios.Add(nuevo);
        await db.SaveChangesAsync();
        var caja = SesionesDeLaTienda.HuellaDeLaLlave("llave-de-prueba-1");
        var otra = SesionesDeLaTienda.HuellaDeLaLlave("otra-llave-de-prueba");
        var conPinDeCajero = sesiones.Abrir(nuevo.Id, caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, nuevo.PinHash, pinPorCambiar: false, pinDeQuienAdministra: false);
        var conPinDeAdmin = sesiones.Abrir(nuevo.Id, otra, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, nuevo.PinHash, pinPorCambiar: true, pinDeQuienAdministra: false);

        var hash4 = Pin.Hash("5151");
        var hash6 = Pin.Hash("515151");
        sesiones.PinPuesto(conPinDeCajero, hash4, pinDeQuienAdministra: false);
        sesiones.PinPuesto(conPinDeAdmin, hash6, pinDeQuienAdministra: true);

        // Simulamos que ambos tienen el hash guardado correspondiente al revisar después de otorgar permiso de administración.
        await db.Usuarios.Where(u => u.Id == nuevo.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PinHash, hash4));
        db.PermisosUsuario.Add(new PapeleriaPos.Nucleo.Control.PermisoUsuario
        {
            UsuarioId = nuevo.Id, Accion = PapeleriaPos.Nucleo.Control.AccionControlada.ConfigurarTienda,
            Nivel = PapeleriaPos.Nucleo.Control.NivelPermiso.Permitido,
        });
        await db.SaveChangesAsync();
        await sesiones.RevisarLosPinAsync(db);

        // El cambio a PIN de 4 cifras NO dejó PinDeQuienAdministra = true, así que su sesión se cierra al ascender.
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(conPinDeCajero, caja).Estado);
        // La sesión con PinDeQuienAdministra = true (por PIN de 6 cifras) solo cerraría si cambia el hash; verificamos por separado:
        var reloj2 = new RelojDePrueba(Inicio);
        var sesiones2 = new SesionesDeLaTienda(reloj2);
        await db.Usuarios.Where(u => u.Id == nuevo.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.PinHash, hash6));
        var admin = sesiones2.Abrir(nuevo.Id, otra, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, nuevo.PinHash, pinPorCambiar: true, pinDeQuienAdministra: false);
        sesiones2.PinPuesto(admin, hash6, pinDeQuienAdministra: true);
        await sesiones2.RevisarLosPinAsync(db);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones2.Revisar(admin, otra).Estado);
        Assert.False(sesiones2.Revisar(admin, otra).Sesion!.PinPorCambiar);
        Assert.True(sesiones2.Revisar(admin, otra).Sesion!.PinDeQuienAdministra);
    }

    [Fact]
    public void Quien_administra_usa_seis_cifras_y_uno_distinto_del_de_antes()
    {
        Assert.Null(PinDeQuienAdministra.Revisar("4821", "4821", administra: false, ""));
        Assert.NotNull(PinDeQuienAdministra.Revisar("482193", "482193", administra: false, ""));
        Assert.NotNull(PinDeQuienAdministra.Revisar("4821", "4821", administra: true, ""));
        Assert.Null(PinDeQuienAdministra.Revisar("482193", "482193", administra: true, Pin.Hash("135790")));
        Assert.NotNull(PinDeQuienAdministra.Revisar("482193", "482199", administra: true, ""));

        // Con el PIN nuevo (la marca y 6 cifras) no hay que cambiarlo; con uno corto o de antes, sí. A quien no administra, nunca.
        Assert.False(PinDeQuienAdministra.PorCambiar(true, Pin.Hash("482193"), "482193"));
        Assert.True(PinDeQuienAdministra.PorCambiar(true, Pin.Hash("4821"), "4821"));
        Assert.False(PinDeQuienAdministra.PorCambiar(false, Pin.Hash("4821"), "4821"));
        Assert.False(Pin.EsDeAntes(Pin.Hash("4821")));
        Assert.False(Pin.EsDeAntes(""));
    }
}
