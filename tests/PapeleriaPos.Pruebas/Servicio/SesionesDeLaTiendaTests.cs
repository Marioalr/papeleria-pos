using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Las sesiones en memoria (auditoría 2, 2G, decisión 4), con el reloj fijo: vencen a sus horas, la de una caja es una por llave, y la de
/// quien cambió de PIN en otro proceso (<c>pin-usuario</c>) se cierra a lo más en 2 minutos. Y el PIN de quien administra (A6-18).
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
        var sesion = sesiones.Abrir(Guid.NewGuid(), llave, uso, unaPorLlave: false, "hash", pinPorCambiar: false);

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

        var primera = sesiones.Abrir(Guid.NewGuid(), caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, "hash", false);
        var segunda = sesiones.Abrir(Guid.NewGuid(), caja, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, "hash", false);
        Assert.Equal(SesionesDeLaTienda.Estado.Vencida, sesiones.Revisar(primera, caja).Estado);
        Assert.Equal(SesionesDeLaTienda.Estado.Vale, sesiones.Revisar(segunda, caja).Estado);

        var unNavegador = sesiones.Abrir(Guid.NewGuid(), pagina, SesionesDeLaTienda.Uso.Caja, unaPorLlave: false, "hash", false);
        var otroNavegador = sesiones.Abrir(Guid.NewGuid(), pagina, SesionesDeLaTienda.Uso.Caja, unaPorLlave: false, "hash", false);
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
        var sesion = sesiones.Abrir(cajero.Id, llave, SesionesDeLaTienda.Uso.Caja, unaPorLlave: true, cajero.PinHash, false);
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
