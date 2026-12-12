using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// Recibir mercancía en el POS con eleventa (docs/propuestas/recibir-mercancia-con-eleventa.md, R2), en la base de aquí: cuándo se abre el
/// candado de recibir (con el «Interruptor con eleventa», terminar el puente, sección 6), qué entra a la bandeja y con qué marca, el kardex del
/// conteo y el corte. Los datos son inventados.
/// </summary>
public sealed class RecibirConEleventaTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly CatalogoMinimo _catalogo = new();
    private readonly Usuario _dueno = new() { Nombre = "Rosa", NombreUsuario = "rosa", Rol = Rol.Dueno };

    /// <summary>Una variante dada de alta solo aquí (sin su ID de eleventa).</summary>
    private readonly Variante _negra;

    public RecibirConEleventaTests() => _negra = new Variante { ProductoId = _catalogo.Pluma.Id, Descripcion = "Negra" };

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        _dueno.EstablecerPin("3333");
        await using var db = _base.Contexto();
        _catalogo.Agregar(db);
        db.AddRange(_dueno, _negra);
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "10", IdNuevo = _catalogo.Azul.Id });
        await db.SaveChangesAsync();
        await IdentidadDeLaInstalacion.FijarAsync(db, _catalogo.Matriz.Id);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();


    private EntradaInventario Entrada(Variante variante) => new()
    {
        SucursalId = _catalogo.Matriz.Id, VarianteId = variante.Id, Cantidad = Cantidad.Piezas(3), CostoUnitarioCentavos = 500, CostoCentavos = 1500,
        CostoEscrito = true, UsuarioId = _dueno.Id, FechaUtc = _base.Reloj.Ahora.UtcDateTime,
    };

    [Fact]
    public async Task Recibir_se_abre_solo_con_el_interruptor_prendido_y_el_puente_escribiendo()
    {
        await using var sinInterruptor = _base.Contexto();
        // Fuera del piloto, como siempre (sin preguntarle nada a la base).
        Assert.True(await RecibirConEleventa.SeRecibeAquiAsync(sinInterruptor, lecturaDeEleventa: false, escribe: false));
        // Sin el interruptor (una herramienta) o con esta PC sin escribirle a eleventa lo del catálogo: el inventario se lleva allá.
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RecibirConEleventa.PorQueNoAsync(sinInterruptor, true, true));

        // En el piloto, apagado: cerrado, y lo dice dónde prenderlo; al guardar es que se apagó (la pantalla ofrece prenderlo otra vez, M8).
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Apagado);
        await using var db = _base.ContextoCon(interruptor);
        Assert.False(await RecibirConEleventa.SeRecibeAquiAsync(db, lecturaDeEleventa: true, escribe: true));
        Assert.Contains("prende el interruptor con eleventa arriba de la pantalla (Alt+E)", await RecibirConEleventa.PorQueNoAsync(db, true, true));
        await Assert.ThrowsAsync<InterruptorApagado>(() => RecibirConEleventa.RevisarAsync(db, true, true));
        // Terminando de mandar, tampoco se captura.
        interruptor.Estado = EstadoDelInterruptor.TerminandoDeMandar;
        await Assert.ThrowsAsync<InterruptorApagado>(() => RecibirConEleventa.RevisarAsync(db, true, true));

        interruptor.Estado = EstadoDelInterruptor.Prendido;
        Assert.True(await RecibirConEleventa.SeRecibeAquiAsync(db, true, true));
        Assert.Null(await RecibirConEleventa.PorQueNoAsync(db, true, true));
        // Pasa, y lo que se guarde a continuación lo pide prendido: si se apaga antes, no se guarda.
        await RecibirConEleventa.RevisarAsync(db, true, true);
        Assert.True(db.ConElInterruptor);
        // Prendido, pero el puente no escribe: sigue cerrado (lo recibido no llegaría a eleventa).
        Assert.False(await RecibirConEleventa.SeRecibeAquiAsync(db, true, escribe: false));
        Assert.Equal(TrastiendaEnElPiloto.InventarioEnEleventa, await RecibirConEleventa.PorQueNoAsync(db, true, escribe: false));
    }

    [Fact]
    public async Task Sin_la_sucursal_de_la_instalacion_no_se_abre_ni_toma_alguna()
    {
        await using (var db = _base.Contexto())
        {
            // Con dos sucursales y sin la fila de la instalación, la base no sabe cuál es la suya.
            db.Sucursales.Add(new Sucursal { Clave = "S2", Nombre = "Sucursal 2" });
            db.RemoveRange(await db.Set<EstaInstalacion>().ToListAsync());
            await db.SaveChangesAsync();
        }
        await using var otra = _base.ContextoCon(new InterruptorDePrueba());

        Assert.Equal(IdentidadDeLaInstalacion.SinSucursal, await RecibirConEleventa.PorQueNoAsync(otra, true, true));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RecibirConEleventa.RevisarAsync(otra, true, true));
        Assert.Equal(IdentidadDeLaInstalacion.SinSucursal, error.Message);
    }

    [Fact]
    public async Task Dos_recepciones_en_el_mismo_segundo_llevan_marcas_distintas()
    {
        await using var db = _base.Contexto();
        var (a, b, c) = (Entrada(_catalogo.Azul), Entrada(_catalogo.Azul), Entrada(_catalogo.Azul));
        db.EntradasInventario.AddRange(a, b, c);
        var ahora = _base.Reloj.Ahora.UtcDateTime.AddMilliseconds(250);

        // Dos en la misma transacción y otra después, todas en el mismo segundo y del mismo producto.
        await RecibirConEleventa.EncolarAsync(db, null, a.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], ahora);
        await RecibirConEleventa.EncolarAsync(db, null, b.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], ahora);
        await db.SaveChangesAsync();
        await RecibirConEleventa.EncolarAsync(db, null, c.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], ahora);
        await db.SaveChangesAsync();

        var marcas = await db.RecepcionesEnEleventa.AsNoTracking().OrderBy(r => r.MarcaUtc).Select(r => r.MarcaUtc).ToListAsync();
        var segundo = new DateTime(ahora.Ticks - ahora.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        Assert.Equal([segundo, segundo.AddSeconds(1), segundo.AddSeconds(2)], marcas);
        Assert.Equal(3, await db.EnviosAEleventa.CountAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion && e.Estado == EstadoEnvioEleventa.Pendiente));
    }

    [Fact]
    public async Task Lo_que_solo_esta_aqui_entra_a_la_recepcion_solo_con_su_alta_en_camino()
    {
        // Con el interruptor prendido.
        await using var db = _base.ContextoCon(new InterruptorDePrueba());
        var (azul, negra) = (Entrada(_catalogo.Azul), Entrada(_negra));
        db.EntradasInventario.AddRange(azul, negra);

        // La negra no está en eleventa y nadie la va a dar de alta allá: no entra nada a la bandeja.
        Assert.Null(await RecibirConEleventa.EncolarAsync(db, null, negra.Id, [new(_negra, Cantidad.Piezas(3), 1500)], _base.Reloj.Ahora.UtcDateTime));
        var envio = await RecibirConEleventa.EncolarAsync(db, null, azul.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], _base.Reloj.Ahora.UtcDateTime);
        await db.SaveChangesAsync();
        Assert.Equal(10, (await db.RecepcionesEnEleventa.SingleAsync(r => r.EnvioId == envio!.Id)).ProductoEleventa);

        // Con el interruptor prendido, tampoco: ya existía solo aquí, y su alta (con su existencia inicial) es del PR 5 del puente. Se queda
        // solo aquí.
        var sinAlta = Entrada(_negra);
        db.EntradasInventario.Add(sinAlta);
        Assert.Null(await RecibirConEleventa.EncolarAsync(db, null, sinAlta.Id, [new(_negra, Cantidad.Piezas(3), 1500)], _base.Reloj.Ahora.UtcDateTime));
        await db.SaveChangesAsync();

        // Con su alta esperando en la bandeja (se creó aquí), la recepción entra sin su producto y la espera.
        var alta = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = _negra.Id, CreadoUtc = _base.Reloj.Ahora.UtcDateTime };
        db.EnviosAEleventa.Add(alta);
        await db.SaveChangesAsync();
        var otra = Entrada(_negra);
        db.EntradasInventario.Add(otra);
        var conAlta = await RecibirConEleventa.EncolarAsync(db, null, otra.Id, [new(_negra, Cantidad.Piezas(3), 1500)], _base.Reloj.Ahora.UtcDateTime);
        await db.SaveChangesAsync();
        Assert.Null((await db.RecepcionesEnEleventa.SingleAsync(r => r.EnvioId == conAlta!.Id)).ProductoEleventa);
        var armada = await RecepcionesParaEleventa.ArmarAsync(db, conAlta!);
        Assert.Null(armada.Recepcion);
        Assert.Contains("Espera a que eleventa tenga «Pluma punto fino Negra»", armada.Espera);
        // Si después su alta queda por revisar, la recepción no va a llegar sola: por revisar, no una espera sin fin (revisión de #305).
        alta.Estado = EstadoEnvioEleventa.PorRevisar;
        await db.SaveChangesAsync();
        armada = await RecepcionesParaEleventa.ArmarAsync(db, conAlta!);
        Assert.Null(armada.Espera);
        Assert.Contains("Eleventa no tiene «Pluma punto fino Negra» y su alta ya no está en la bandeja", armada.PorRevisar);
        // Lo que no se puede quitar: el que eleventa sí tiene, ni el último de una recepción.
        await Assert.ThrowsAsync<InvalidOperationException>(() => RecepcionesParaEleventa.QuitarAsync(db, conAlta!, _negra.Id, _dueno.Id, _base.Reloj.Ahora.UtcDateTime));
        await Assert.ThrowsAsync<InvalidOperationException>(() => RecepcionesParaEleventa.QuitarAsync(db, envio!, _catalogo.Azul.Id, _dueno.Id, _base.Reloj.Ahora.UtcDateTime));

        // Ya entró su alta (tiene su ID): la recepción se arma con él, y el costo de cada uno es lo que vale entre cuántos son.
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "77", IdNuevo = _negra.Id });
        await db.SaveChangesAsync();
        armada = await RecepcionesParaEleventa.ArmarAsync(db, conAlta!);
        Assert.Equal([new RenglonParaRecibir(77, 3, 5)], armada.Recepcion!.Renglones);
    }

    [Fact]
    public async Task Una_recepcion_pendiente_no_detiene_el_corte_del_turno_del_puente()
    {
        await using var db = _base.Contexto();
        var entrada = Entrada(_catalogo.Azul);
        db.EntradasInventario.Add(entrada);
        await RecibirConEleventa.EncolarAsync(db, null, entrada.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], _base.Reloj.Ahora.UtcDateTime);
        await db.SaveChangesAsync();

        // No lleva turno: no queda anotada en el turno del puente ni lo retiene; el corte Z del último turno lo cierra aunque la recepción espere
        // (sin red con eleventa).
        var propio = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 0, _base.Reloj.Ahora.UtcDateTime);
        await db.SaveChangesAsync();
        Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, propio.Id)).Termino);
        Assert.True(TipoEnvioEleventa.Recepcion.SinTurno());
    }

    [Fact]
    public void El_kardex_del_conteo_no_cuenta_los_recibos_que_escribio_el_pos()
    {
        var contado = new DateTime(2026, 3, 9, 10, 0, 0);
        var leido = new KardexDeEleventa.Leido(new Dictionary<int, decimal> { [10] = 20 },
        [
            // El POS recibió 5 (ya están aquí, en su entrada) y alguien recibió 3 en eleventa.
            new(1, 10, contado.AddMinutes(1), 5, null, Recibo: 831, null, null),
            new(2, 10, contado.AddMinutes(2), 3, null, Recibo: 900, null, null),
        ]);

        var movido = KardexDeEleventa.Calcular(leido, new LoDelPosEnElKardex(new HashSet<int>(), new HashSet<int>(), new HashSet<(int, DateTime)>(), new HashSet<int> { 831 }), [10]);

        Assert.Equal(Cantidad.Piezas(3), movido[10].Movido);
    }

    [Fact]
    public async Task El_kardex_del_conteo_no_cuenta_por_su_marca_la_recepcion_cuyo_recibo_no_se_supo_y_de_la_capturada_a_mano_no_se_sabe()
    {
        await using var db = _base.Contexto();
        var (a, b) = (Entrada(_catalogo.Azul), Entrada(_catalogo.Azul));
        db.EntradasInventario.AddRange(a, b);
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "11", IdNuevo = _negra.Id });
        await db.SaveChangesAsync();
        var ahora = _base.Reloj.Ahora.UtcDateTime;
        // Una recepción de la pluma azul (producto 10) que entró allá sin que aquí se supiera su recibo; otra de la negra (11), de antes de contar,
        // que alguien marcó «Ya la capturé en eleventa».
        var sinSaberse = await RecibirConEleventa.EncolarAsync(db, null, a.Id, [new(_catalogo.Azul, Cantidad.Piezas(3), 1500)], ahora);
        var aMano = await RecibirConEleventa.EncolarAsync(db, null, b.Id, [new(_negra, Cantidad.Piezas(4), 1500)], ahora.AddHours(-1));
        aMano!.Estado = EstadoEnvioEleventa.AMano;
        await db.SaveChangesAsync();
        var contado = HoraMexico.ALocal(ahora).AddMinutes(-30);
        var marca = HoraMexico.ALocal((await db.RecepcionesEnEleventa.SingleAsync(r => r.EnvioId == sinSaberse!.Id)).MarcaUtc);
        var leido = new KardexDeEleventa.Leido(new Dictionary<int, decimal> { [10] = 20, [11] = 9 },
        [
            // El recibo del POS (su marca) y otro de eleventa de la azul; el F4 a mano de la negra, media hora después de su recepción y de contar.
            new(1, 10, marca, 3, null, Recibo: 900, null, null),
            new(2, 10, marca.AddMinutes(5), 2, null, Recibo: 901, null, null),
            new(3, 11, contado.AddMinutes(10), 4, null, Recibo: 902, null, null),
        ]);

        var movido = KardexDeEleventa.Calcular(leido, await KardexDeEleventa.DelPosAsync(db, leido), [10, 11]);

        // La azul: solo lo que recibió eleventa (2), no el recibo del POS. La negra: no se sabe (no se suma su F4 a mano).
        Assert.Equal((Cantidad.Piezas(2), (string?)null), (movido[10].Movido, movido[10].NoSeSabe));
        Assert.Equal((Cantidad.Cero, "una recepción del POS capturada a mano en eleventa"), (movido[11].Movido, movido[11].NoSeSabe));
    }
}
