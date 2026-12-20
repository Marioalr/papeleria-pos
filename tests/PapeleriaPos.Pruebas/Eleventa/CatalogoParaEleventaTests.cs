using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Lo que une el catálogo del POS con el puente cuando el POS manda en él (central-catalogo-unico.md, paso A3; terminar el puente, sección 5):
/// qué entra a la bandeja (lo que se guarda, en el mismo guardado, uno pendiente por variante), cómo se arma lo que se le manda a eleventa
/// y qué se guarda al entrar. Sin Firebird: lo de eleventa está en <see cref="ProductoEnEleventaTests"/>.
/// </summary>
public class CatalogoParaEleventaTests
{
    private static readonly DateTime Ahora = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>Quien captura los costos.</summary>
    private static readonly Usuario Encargado = new() { Nombre = "Luis", NombreUsuario = "luis" };

    /// <param name="posManda">El «Interruptor con eleventa» prendido (si no, apagado). Esta PC le escribe a eleventa lo del catálogo.</param>
    private static async Task<(BaseEnMemoria Base, CatalogoMinimo Catalogo)> TiendaAsync(bool posManda = true)
    {
        var b = await BaseEnMemoria.CrearAsync();
        var c = new CatalogoMinimo();
        await using var db = b.Contexto();
        c.Agregar(db);
        db.Precios.AddRange(new Precio { VarianteId = c.Azul.Id, PrecioCentavos = 1200 },
            new Precio { VarianteId = c.Azul.Id, CantidadMinima = Cantidad.Piezas(12), PrecioCentavos = 1000 });
        db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = c.Matriz.Id });
        db.Usuarios.Add(new Usuario { Id = Encargado.Id, Nombre = Encargado.Nombre, NombreUsuario = Encargado.NombreUsuario });
        await db.SaveChangesAsync();
        // Ya sembrado (lo de antes no se manda): desde aquí, los contextos con el interruptor.
        b.Interruptor = new InterruptorDePrueba(posManda ? EstadoDelInterruptor.Prendido : EstadoDelInterruptor.Apagado);
        return (b, c);
    }

    private static Task<List<EnvioAEleventa>> BandejaAsync(PosDbContext db) =>
        db.EnviosAEleventa.AsNoTracking().Where(e => e.Tipo == TipoEnvioEleventa.Producto).ToListAsync();

    [Fact]
    public async Task Lo_que_se_guarda_con_el_interruptor_prendido_entra_a_la_bandeja_en_el_mismo_guardado()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        Guid otra;
        await using (var db = b.Contexto())
        {
            // La azul ya está en eleventa. Prenderlo no pone nada: ni lo de antes ni «todo la primera vez» (terminar el puente, sección 5).
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
            await db.SaveChangesAsync();
            Assert.Empty(await BandejaAsync(db));
            // Una segunda variante, nueva (su alta), y un servicio, que no va a eleventa: entra solo la variante, al guardarla.
            var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
            var engargolado = new Producto { Nombre = "Engargolado", DepartamentoId = c.Escritura.Id, Tipo = TipoProducto.Servicio };
            db.AddRange(roja, engargolado, new Variante { ProductoId = engargolado.Id });
            await db.SaveChangesAsync();
            otra = roja.Id;
        }
        await using (var db = b.Contexto())
        {
            Assert.Equal([otra], (await BandejaAsync(db)).Select(e => e.VarianteId!.Value));
            // Un cambio de precio pone la suya; otro cambio mientras espera no la pone dos veces.
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1300;
            await db.SaveChangesAsync();
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1350;
            await db.SaveChangesAsync();
            Assert.Equal(new[] { c.Azul.Id, otra }.Order(), (await BandejaAsync(db)).Select(e => e.VarianteId!.Value).Order());
        }

        // Ya llegaron (la roja ya está en eleventa): otro cambio de precio pone otra vez solo esa variante, y un costo capturado solo, también.
        await using (var db = b.Contexto())
        {
            foreach (var e in await db.EnviosAEleventa.ToListAsync())
                e.Estado = EstadoEnvioEleventa.Enviada;
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "346", IdNuevo = otra });
            await db.SaveChangesAsync();
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1400;
            await db.SaveChangesAsync();
            Assert.Equal(c.Azul.Id, (await BandejaAsync(db)).Single(e => e.Estado == EstadoEnvioEleventa.Pendiente).VarianteId);

            (await db.EnviosAEleventa.SingleAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente)).Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            db.CostosCapturados.Add(new CostoCapturado { VarianteId = otra, CostoUnitarioCentavos = 500, UsuarioId = Encargado.Id, FechaUtc = Ahora.AddMinutes(1) });
            await db.SaveChangesAsync();
            Assert.Equal(otra, (await BandejaAsync(db)).Single(e => e.Estado == EstadoEnvioEleventa.Pendiente).VarianteId);
        }

        // Lo que viene de eleventa (la lectura, la importación) no entra; con el interruptor apagado, el cambio de lo que eleventa ya tiene
        // tampoco (respuesta 1 de la revisora del PR 3).
        var interruptor = (InterruptorDePrueba)b.Interruptor!;
        await using (var db = b.Contexto())
        {
            foreach (var e in await db.EnviosAEleventa.ToListAsync())
                e.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            using (db.SinEncolarElCatalogo())
            {
                (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1500;
                await db.SaveChangesAsync();
            }
            Assert.True(db.EncolarElCatalogo);
            foreach (var estado in new[] { EstadoDelInterruptor.Apagado, EstadoDelInterruptor.TerminandoDeMandar })
            {
                interruptor.Estado = estado;
                (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos += 100;
                await db.SaveChangesAsync();
                Assert.DoesNotContain(await BandejaAsync(db), e => e.Estado == EstadoEnvioEleventa.Pendiente);
            }

            // Lo que se crea sí: su alta va en cualquier estado del interruptor (sección 3.2).
            var verde = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Verde" };
            db.Variantes.Add(verde);
            await db.SaveChangesAsync();
            Assert.Equal(verde.Id, (await BandejaAsync(db)).Single(e => e.Estado == EstadoEnvioEleventa.Pendiente).VarianteId);
        }

        // Sin que esta PC le escriba a eleventa lo del catálogo (sin la opción de la PC), nada entra, ni lo que se crea.
        (interruptor.Estado, interruptor.DaDeAlta) = (EstadoDelInterruptor.Prendido, false);
        await using (var db = b.Contexto())
        {
            db.Variantes.Add(new Variante { ProductoId = c.Pluma.Id, Descripcion = "Morada" });
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos += 100;
            await db.SaveChangesAsync();
            Assert.Single(await BandejaAsync(db), e => e.Estado == EstadoEnvioEleventa.Pendiente);
        }
    }

    [Fact]
    public async Task Lo_que_se_guarda_pidiendo_el_interruptor_no_se_guarda_si_ya_no_esta_prendido()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        var interruptor = (InterruptorDePrueba)b.Interruptor!;
        await using (var db = b.Contexto())
        {
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
            await db.SaveChangesAsync();
        }

        // Quien guarda lo de eleventa con el interruptor prendido lo dice; si al guardar ya no lo está, no se guarda nada (M8).
        await using (var db = b.Contexto())
        {
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1300;
            db.ConElInterruptor = true;
            interruptor.Estado = EstadoDelInterruptor.Apagado;
            await Assert.ThrowsAsync<InterruptorApagado>(() => db.SaveChangesAsync());
            Assert.False(db.ConElInterruptor);
        }
        await using (var db = b.Contexto())
        {
            Assert.Equal(1200, (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos);
            Assert.Empty(await BandejaAsync(db));

            // Prendido, se guarda y entra a la bandeja; la marca es de un solo guardado.
            interruptor.Estado = EstadoDelInterruptor.Prendido;
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1300;
            db.ConElInterruptor = true;
            await db.SaveChangesAsync();
            Assert.False(db.ConElInterruptor);
            Assert.Equal(c.Azul.Id, (await BandejaAsync(db)).Single().VarianteId);
        }
    }

    [Fact]
    public async Task Lo_que_ya_existia_solo_aqui_no_se_da_de_alta_al_editarlo_y_un_alta_por_revisar_se_vuelve_a_intentar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Desde el PR 5 del puente (secciones 3.2 y 3.4): la azul, que solo está aquí, sí se encola al editarla (su alta va con existencia inicial).
        (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1300;
        db.CodigosBarras.Add(new CodigoBarras { Codigo = "7509999999990", PresentacionId = c.Pieza.Id });
        await db.SaveChangesAsync();
        Assert.Equal([c.Azul.Id], (await BandejaAsync(db)).Select(e => e.VarianteId!.Value));

        // Una nueva sí va (al crearla). Si su alta queda por revisar, un cambio la vuelve a intentar, como antes.
        var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        db.Variantes.Add(roja);
        await db.SaveChangesAsync();
        var alta = (await BandejaAsync(db)).Single(e => e.VarianteId == roja.Id);
        Assert.Equal(roja.Id, alta.VarianteId);
        (await db.EnviosAEleventa.SingleAsync(e => e.Id == alta.Id)).Estado = EstadoEnvioEleventa.PorRevisar;
        await db.SaveChangesAsync();
        db.Precios.Add(new Precio { VarianteId = roja.Id, PrecioCentavos = 1200 });
        await db.SaveChangesAsync();
        Assert.Contains(roja.Id, (await BandejaAsync(db)).Where(e => e.Estado == EstadoEnvioEleventa.Pendiente).Select(e => e.VarianteId!.Value));

        // Una que el usuario dejó fuera («No va a eleventa») se vuelve a intentar si se edita (PR 5: toda variante no emparejada va al editarse).
        foreach (var e in await db.EnviosAEleventa.Where(e => e.VarianteId == roja.Id).ToListAsync())
            e.Estado = EstadoEnvioEleventa.Descartada;
        await db.SaveChangesAsync();
        (await db.Precios.SingleAsync(p => p.VarianteId == roja.Id)).PrecioCentavos = 1250;
        await db.SaveChangesAsync();
        Assert.Contains(roja.Id, (await BandejaAsync(db)).Where(e => e.Estado == EstadoEnvioEleventa.Pendiente).Select(e => e.VarianteId!.Value));
    }

    [Fact]
    public async Task Se_arma_con_lo_que_dice_el_pos_al_mandarlo()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Sin el F11 emparejado, ni costo capturado, vacíos: los de eleventa no se tocan (un alta va sin mayoreo).
        var sinMayoreo = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!;
        Assert.Equal(((decimal?)null, (decimal?)null, (int?)null), (sinMayoreo.Mayoreo, sinMayoreo.Costo, sinMayoreo.ProductoId));
        Assert.Null(sinMayoreo.CostoAMano);

        // Un producto de eleventa (su número 345), con su departamento emparejado y el F11 emparejado con la escala de 12.
        db.MapeosImportacion.AddRange(
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id });
        var visto = new MayoreoPorRevisar { VarianteId = c.Azul.Id, PrecioMayoreoCentavos = 1000, MenudeoCentavos = 1200, Motivo = "Cambió en eleventa" };
        visto.Resolver("Desde 12", Ahora, Cantidad.Piezas(12));
        db.MayoreoPorRevisar.Add(visto);
        db.CostosCapturados.Add(new CostoCapturado { VarianteId = c.Azul.Id, CostoUnitarioCentavos = 640, UsuarioId = Encargado.Id, FechaUtc = Ahora });
        (await db.CodigosBarras.SingleAsync()).Codigo = "PLU-AZ";
        db.CodigosBarras.Add(new CodigoBarras { Codigo = "7501234567890", PresentacionId = c.Pieza.Id });
        await db.SaveChangesAsync();

        // Sin la marca de encender (no se ha encendido, o se apagó), ningún costo del historial cuenta como capturado a mano. El último costo
        // va siempre, pero el puente solo lo escribe en un alta (también si lo emparejado se eliminó allá).
        var sinEncender = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!;
        Assert.Equal(((decimal?)6.4m, (decimal?)null), (sinEncender.Costo, sinEncender.CostoAMano));
        db.Secuencias.Add(new Secuencia { Nombre = CatalogoParaEleventa.Encendido, Valor = Ahora.AddMinutes(-1).Ticks });
        await db.SaveChangesAsync();

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        var p = armado.Producto!;
        Assert.Equal(345, p.ProductoId);
        Assert.Equal("Pluma punto fino Azul", p.Nombre);
        // El de fábrica primero: es el que lleva un alta.
        Assert.Equal(["7501234567890", "PLU-AZ"], p.Codigos);
        Assert.Equal(new DepartamentoParaEleventa(5, "Escritura", [5]), p.Departamento);
        // Ya está en eleventa: el costo a mano solo va si se capturó después de lo último que se le mandó y de encender.
        Assert.Equal((false, 1, 12m, (decimal?)10m, (decimal?)6.4m, (decimal?)6.4m, true, false),
            (p.AGranel, p.Medida, p.Precio, p.Mayoreo, p.Costo, p.CostoAMano, p.UsaInventario, p.DarDeBaja));

        // Ya se le mandó después de ese costo: ya no va.
        db.EnviosAEleventa.Add(new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora, Estado = EstadoEnvioEleventa.Enviada, EnviadaUtc = Ahora.AddMinutes(1),
        });
        await db.SaveChangesAsync();
        Assert.Null((await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.CostoAMano);
    }

    [Fact]
    public async Task Lo_que_ya_no_se_vende_se_da_de_baja_si_eleventa_lo_tiene()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        (await db.Productos.SingleAsync()).Activo = false;
        await db.SaveChangesAsync();

        var sinEleventa = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
        await db.SaveChangesAsync();
        var conEleventa = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        Assert.True(sinEleventa.Descartada);
        Assert.Null(sinEleventa.Producto);
        Assert.Equal((345, true), (conEleventa.Producto!.ProductoId, conEleventa.Producto.DarDeBaja));
    }

    [Fact]
    public async Task Un_codigo_una_presentacion_o_lo_que_se_quita_ponen_su_variante()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        Guid roja;
        await using (var db = b.Contexto())
        using (db.SinEncolarElCatalogo())
        {
            var v = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
            db.AddRange(v, new Presentacion { VarianteId = v.Id, Nombre = "Pieza", EsBase = true, Factor = Cantidad.Piezas(1) });
            // Las dos ya están en eleventa: sus cambios van.
            db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
                new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "346", IdNuevo = v.Id });
            await db.SaveChangesAsync();
            roja = v.Id;
        }
        async Task<List<Guid>> EntraronAsync()
        {
            await using var db = b.Contexto();
            var pendientes = await db.EnviosAEleventa.Where(e => e.Estado == EstadoEnvioEleventa.Pendiente).ToListAsync();
            foreach (var e in pendientes)
                e.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            return pendientes.Select(e => e.VarianteId!.Value).Order().ToList();
        }

        // Un código nuevo en la pieza de la azul (su presentación no está en memoria: se lee de la base).
        await using (var db = b.Contexto())
        {
            db.CodigosBarras.Add(new CodigoBarras { Codigo = "7509999999990", PresentacionId = c.Pieza.Id });
            await db.SaveChangesAsync();
        }
        Assert.Equal([c.Azul.Id], await EntraronAsync());
        // Una caja nueva de la roja.
        await using (var db = b.Contexto())
        {
            db.Presentaciones.Add(new Presentacion { VarianteId = roja, Nombre = "Caja", Factor = Cantidad.Piezas(12) });
            await db.SaveChangesAsync();
        }
        Assert.Equal([roja], await EntraronAsync());
        // Se quita el código: va la variante de la que era.
        await using (var db = b.Contexto())
        {
            db.CodigosBarras.Remove(await db.CodigosBarras.SingleAsync(x => x.Codigo == "7509999999990"));
            await db.SaveChangesAsync();
        }
        Assert.Equal([c.Azul.Id], await EntraronAsync());
        // El producto (su nombre): van sus dos variantes.
        await using (var db = b.Contexto())
        {
            (await db.Productos.SingleAsync(p => p.Id == c.Pluma.Id)).Nombre = "Pluma fina";
            await db.SaveChangesAsync();
        }
        Assert.Equal(new[] { c.Azul.Id, roja }.Order(), await EntraronAsync());
        // Lo que no va en la copia ni a eleventa (su nombre en eleventa), no.
        await using (var db = b.Contexto())
        {
            (await db.Variantes.SingleAsync(v => v.Id == roja)).NombreEnEleventa = "PLUMA ROJA";
            await db.SaveChangesAsync();
        }
        Assert.Empty(await EntraronAsync());
    }

    [Fact]
    public async Task Sin_precio_por_pieza_queda_por_revisar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.Precios.RemoveRange(db.Precios.Where(p => p.CantidadMinima == Cantidad.Piezas(1)));
        await db.SaveChangesAsync();

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        Assert.Null(armado.Producto);
        Assert.False(armado.Descartada);
        Assert.Contains("no tiene precio por pieza", armado.PorRevisar);
    }

    [Fact]
    public async Task Al_entrar_un_alta_se_guarda_su_numero_y_el_departamento_emparejado_sin_poner_a_los_demas()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        Guid otra;
        await using (var db = b.Contexto())
        using (db.SinEncolarElCatalogo())
        {
            var lapiz = new Producto { Nombre = "Lápiz", DepartamentoId = c.Escritura.Id };
            var hb = new Variante { ProductoId = lapiz.Id };
            db.AddRange(lapiz, hb);
            // Tenía un producto de eleventa que se eliminó allá: el alta nueva lo reemplaza.
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "99", IdNuevo = c.Azul.Id });
            await db.SaveChangesAsync();
            otra = hb.Id;
        }
        await using (var db = b.Contexto())
        {
            var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
            db.EnviosAEleventa.Add(envio);
            var nota = await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(3176, Alta: true, Baja: false, ["alta"], Departamento: 5), Ahora);
            await db.SaveChangesAsync();
            Assert.Null(nota);
            Assert.Equal(3176, envio.IdEleventa);
        }
        await using (var db = b.Contexto())
        {
            Assert.Equal(["3176"], await db.MapeosImportacion.Where(m => m.Entidad == nameof(Variante) && m.IdNuevo == c.Azul.Id).Select(m => m.IdOrigen).ToListAsync());
            Assert.Equal("5", await db.MapeosImportacion.Where(m => m.Entidad == nameof(Departamento) && m.IdNuevo == c.Escritura.Id).Select(m => m.IdOrigen).SingleAsync());
            // Los demás productos de ese departamento no van a la bandeja: a lo que ya está allá no se le cambia el departamento (terminar el
            // puente, sección 5, «Solo en altas»). El emparejado sirve para sus altas.
            Assert.DoesNotContain(await BandejaAsync(db), e => e.VarianteId == otra);
            Assert.Equal(3176, await CatalogoParaEleventa.ProductoDeEleventaAsync(db, c.Azul.Id));
        }
    }

    [Fact]
    public async Task Un_departamento_que_no_se_pudo_poner_avisa_una_vez_y_se_quita_al_ponerse()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envio);
        var falta = new ProductoEnEleventa(345, false, false, [], null, FaltaElDepartamento: "El departamento «Escritura y dibujo profesional» tiene más de 20 letras.");

        Assert.Null(await CatalogoParaEleventa.AlEntrarAsync(db, envio, falta, Ahora));
        await db.SaveChangesAsync();
        Assert.Null(await CatalogoParaEleventa.AlEntrarAsync(db, envio, falta, Ahora));
        await db.SaveChangesAsync();

        var aviso = await db.Avisos.SingleAsync(a => a.RetiradoUtc == null);
        Assert.Equal((ModulosDeAvisos.Eleventa.Clave, c.Matriz.Id), (aviso.Modulo, aviso.SucursalId));
        Assert.Contains("más de 20 letras", aviso.Texto);

        // Cuando ya se puso (se acortó el nombre aquí), el aviso se quita.
        await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(345, false, false, [], 5), Ahora);
        await db.SaveChangesAsync();
        Assert.False(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null));
    }

    [Fact]
    public async Task Un_numero_de_eleventa_que_ya_es_de_otro_no_se_empareja_dos_veces()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var otro = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        db.Variantes.Add(otro);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = otro.Id },
            // El departamento 5 de eleventa ya es de otro departamento de aquí.
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = Ids.Nuevo() });
        await db.SaveChangesAsync();
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envio);

        var nota = await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(345, Alta: true, Baja: false, ["alta"], 5), Ahora);
        await db.SaveChangesAsync();

        Assert.Contains("ya está emparejado con otro", nota);
        Assert.Null(await CatalogoParaEleventa.ProductoDeEleventaAsync(db, c.Azul.Id));
        Assert.Null(await CatalogoParaEleventa.DepartamentoDeEleventaAsync(db, c.Escritura.Id));
    }

    [Fact]
    public async Task Lo_juntado_en_la_depuracion_no_se_toca_en_eleventa()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var destino = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        db.Variantes.Add(destino);
        await db.SaveChangesAsync();
        (await db.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).JuntadaEnId = destino.Id;
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
        await db.SaveChangesAsync();

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        Assert.True(armado.Descartada);
        Assert.Null(armado.Producto);
    }

    [Fact]
    public async Task Un_departamento_que_cambia_aqui_no_va_a_eleventa()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var especial = new Departamento { Nombre = "Productos Comunes" };
        db.Departamentos.Add(especial);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "9", IdNuevo = especial.Id });
        await db.SaveChangesAsync();

        // Ni su nombre, ni desactivarlo, ni los especiales de eleventa: desde aquí los departamentos nunca se renombran ni se borran allá
        // (terminar el puente, sección 5, «Solo en altas»), y sus productos tampoco van.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura fina";
        especial.Nombre = "Varios";
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Activo = false;
        especial.Activo = false;
        await db.SaveChangesAsync();

        Assert.Empty(await db.EnviosAEleventa.ToListAsync());
        // Lo que sí usa: su nombre de ahora, para el alta de un producto suyo.
        Assert.Equal(new DepartamentoParaEleventa(5, "Escritura fina", [5]), await CatalogoParaEleventa.DepartamentoAsync(db, c.Escritura.Id));
    }

    [Fact]
    public async Task El_candado_del_catalogo_sale_del_interruptor_y_dice_que_se_apago_si_se_podia_prender()
    {
        var (b, _) = await TiendaAsync(posManda: false);
        await using var __ = b;
        var interruptor = (InterruptorDePrueba)b.Interruptor!;
        await using var db = b.Contexto();

        // Fuera del piloto no hay candado; en el piloto, sin el interruptor prendido, sí (también terminando de mandar).
        Assert.False(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, lecturaDeEleventa: false));
        Assert.True(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, lecturaDeEleventa: true));
        interruptor.Estado = EstadoDelInterruptor.TerminandoDeMandar;
        Assert.True(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, lecturaDeEleventa: true));
        interruptor.Estado = EstadoDelInterruptor.Prendido;
        Assert.False(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, lecturaDeEleventa: true));

        // El «no» al guardar: si esta PC lo puede prender, se apagó a media captura (la pantalla ofrece prenderlo otra vez); si no, se hace allá.
        Assert.IsType<InterruptorApagado>(TrastiendaEnElPiloto.CandadoDelCatalogo(db));
        interruptor.DaDeAlta = false;
        Assert.Equal(TrastiendaEnElPiloto.ProductosEnEleventa, Assert.IsType<InvalidOperationException>(TrastiendaEnElPiloto.CandadoDelCatalogo(db)).Message);
        // Sin el interruptor (una herramienta): candado en el piloto, como apagado.
        await using var sinInterruptor = new PosDbContext(new DbContextOptionsBuilder<PosDbContext>().UseSqlite(db.Database.GetDbConnection()).Options);
        Assert.True(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(sinInterruptor, lecturaDeEleventa: true));
    }

    [Fact]
    public async Task Un_producto_en_la_bandeja_no_detiene_el_corte_del_turno_propio()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.EnviosAEleventa.AddRange(new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora },
            new EnvioAEleventa { Tipo = TipoEnvioEleventa.Departamento, DepartamentoId = c.Escritura.Id, CreadoUtc = Ahora });
        await db.SaveChangesAsync();

        // El cierre que se manda cierra el turno del puente: el catálogo no lleva turno, no queda anotado en él ni lo retiene.
        var propio = await TurnoPropioEnEleventa.ParaEscribirAsync(db, 4, 0, Ahora);
        await db.SaveChangesAsync();
        Assert.True((await TurnoPropioEnEleventa.ComoVaAsync(db, propio.Id, Ids.Nuevo())).Termino);
    }

    [Fact]
    public async Task Guardar_un_catalogo_grande_lo_pone_en_la_bandeja_en_el_mismo_guardado()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Como «Productos en Excel» con unos miles de productos: un solo guardado.
        for (var i = 0; i < 3000; i++)
        {
            var producto = new Producto { Nombre = $"Producto {i}", DepartamentoId = c.Escritura.Id };
            var variante = new Variante { ProductoId = producto.Id };
            db.AddRange(producto, variante, new Precio { VarianteId = variante.Id, PrecioCentavos = 1000 + i });
        }
        var inicio = System.Diagnostics.Stopwatch.StartNew();
        await db.SaveChangesAsync();
        var tardo = inicio.Elapsed;

        await using var lectura = b.Contexto();
        Assert.Equal(3000, await lectura.EnviosAEleventa.CountAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente));
        Assert.True(tardo < TimeSpan.FromMinutes(1), $"Tardó {tardo}.");
    }

    [Fact]
    public async Task El_kilo_queda_por_revisar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        (await db.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).UnidadBase = UnidadBase.Kilogramo;
        await db.SaveChangesAsync();

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        Assert.Null(armado.Producto);
        Assert.False(armado.Descartada);
        Assert.Contains("kilo", armado.PorRevisar);
    }

    [Fact]
    public async Task Apagarlo_no_descarta_lo_que_espera_ni_su_costo_a_mano()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
        db.Secuencias.Add(new Secuencia { Nombre = CatalogoParaEleventa.Encendido, Valor = b.Reloj.GetUtcNow().UtcDateTime.Ticks });
        await db.SaveChangesAsync();

        // Con el interruptor prendido: un costo capturado a mano entra a la bandeja.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        db.CostosCapturados.Add(new CostoCapturado { VarianteId = c.Azul.Id, CostoUnitarioCentavos = 640, UsuarioId = Encargado.Id, FechaUtc = b.Reloj.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync();
        // Se apaga: sigue esperando, sostiene «Terminando de mandar», y llega con su costo (terminar el puente, sección 5, G2 a).
        ((InterruptorDePrueba)b.Interruptor!).Estado = EstadoDelInterruptor.Apagado;

        Assert.Equal(EstadoEnvioEleventa.Pendiente, (await BandejaAsync(db)).Single().Estado);
        Assert.Equal((1, (string?)null), await PapeleriaPos.Servicio.InterruptorConEleventa.LoQueSostieneAsync(db, null));
        Assert.Equal(6.4m, (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.CostoAMano);
    }

    [Fact]
    public async Task El_aviso_de_un_departamento_que_no_cabe_se_queda_hasta_que_un_alta_lo_pone()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura y dibujo profesional";
        await db.SaveChangesAsync();
        // Un alta cuyo departamento no cupo allá: avisa.
        var alta = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(alta);
        await CatalogoParaEleventa.AlEntrarAsync(db, alta, new ProductoEnEleventa(345, true, false, [], null,
            FaltaElDepartamento: "El departamento «Escritura y dibujo profesional» tiene más de 20 letras."), Ahora);
        await db.SaveChangesAsync();
        Assert.True(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null && a.Texto.Contains("más de 20 letras")));

        // Otro producto suyo entra en uno de allá mientras el nombre sigue sin caber: el aviso se queda.
        var otro = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora.AddMinutes(1) };
        db.EnviosAEleventa.Add(otro);
        await CatalogoParaEleventa.AlEntrarAsync(db, otro, new ProductoEnEleventa(346, true, false, [], 5), Ahora);
        await db.SaveChangesAsync();
        Assert.True(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null && a.Texto.Contains("más de 20 letras")));

        // Con un nombre que cabe, el alta siguiente lo pone y el aviso se quita.
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura y dibujo";
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.AlEntrarAsync(db, otro, new ProductoEnEleventa(346, true, false, [], 5), Ahora);
        await db.SaveChangesAsync();
        Assert.False(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null));
    }

    [Fact]
    public async Task Lo_que_se_vende_por_kilo_tambien_se_da_de_baja()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id });
        var azul = await db.Variantes.SingleAsync(v => v.Id == c.Azul.Id);
        (azul.UnidadBase, azul.Activa) = (UnidadBase.Kilogramo, false);
        await db.SaveChangesAsync();

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        Assert.True(armado.Producto!.DarDeBaja);
        Assert.Equal(345, armado.Producto.ProductoId);
    }

    [Fact]
    public async Task Terminando_de_mandar_lo_sostienen_los_cambios_de_lo_que_eleventa_tiene_no_un_alta_sola_ni_lo_por_revisar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        Assert.Equal((0, (string?)null), await PapeleriaPos.Servicio.InterruptorConEleventa.LoQueSostieneAsync(db, null));

        // La pluma azul ya está en eleventa; una roja, nueva aquí; un lápiz que eleventa tiene y quedó por revisar.
        var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        var lapiz = new Producto { Nombre = "Lápiz", DepartamentoId = c.Escritura.Id };
        var hb = new Variante { ProductoId = lapiz.Id };
        db.AddRange(roja, lapiz, hb);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "346", IdNuevo = hb.Id });
        await db.SaveChangesAsync();
        (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1500;
        await db.SaveChangesAsync();
        (await db.EnviosAEleventa.SingleAsync(e => e.VarianteId == hb.Id)).Estado = EstadoEnvioEleventa.PorRevisar;
        await db.SaveChangesAsync();

        // El cambio de la azul lo sostiene; el alta sola de la roja no (N2, respuesta 2 de la revisora del PR 3), ni lo por revisar del lápiz:
        // no llega solo, y lo protege la lectura hasta que se resuelva.
        Assert.Equal(3, await db.EnviosAEleventa.CountAsync());
        Assert.Equal(1, (await PapeleriaPos.Servicio.InterruptorConEleventa.LoQueSostieneAsync(db, null)).Faltan);
        // Si la lectura no puede leer eleventa, dice por qué tarda.
        Assert.Equal("eleventa no contesta desde las 16:31",
            (await PapeleriaPos.Servicio.InterruptorConEleventa.LoQueSostieneAsync(db, HoraMexico.AUtc(new DateTime(2026, 12, 11, 16, 31, 0)))).Tardan);
    }

    [Fact]
    public void El_emparejado_es_el_mas_bajo_que_siga_activo_alla()
    {
        Assert.Equal(6, CatalogoParaEleventa.EmparejadoActivo([9, 6, 7], id => id != 7));
        Assert.Equal(9, CatalogoParaEleventa.EmparejadoActivo([9, 6], id => id == 9));
        Assert.Null(CatalogoParaEleventa.EmparejadoActivo([9, 6], _ => false));
    }

    // ── Terminar el puente, sección 1: el nombre propio en el POS ──

    [Fact]
    public async Task El_alta_va_con_el_nombre_que_ya_tuvo_en_eleventa_y_al_entrar_se_guarda_sin_subir_la_version()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Sin el de eleventa guardado, el de aquí.
        Assert.Equal("Pluma punto fino Azul", (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.Nombre);
        // Uno que estuvo allá y se eliminó: se vuelve a dar de alta con el suyo.
        (await db.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).NombreEnEleventa = "PLUMA PF AZUL";
        await db.SaveChangesAsync();
        Assert.Equal("PLUMA PF AZUL", (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.Nombre);

        var version = await db.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync();
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envio);
        await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(3176, Alta: true, Baja: false, ["alta"], 5, Nombre: "PLUMA P/F AZUL  "), Ahora);
        await db.SaveChangesAsync();

        await using var lectura = b.Contexto();
        Assert.Equal("PLUMA P/F AZUL", (await lectura.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).NombreEnEleventa);
        // Es del puente: no va en la copia de las cajas.
        Assert.Equal(version, await lectura.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync());
    }

    [Fact]
    public async Task El_primer_intento_de_un_alta_fija_su_nombre_su_codigo_y_su_hora_y_los_reintentos_van_con_esos()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var version = await db.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync();
        var primero = Ahora.AddMilliseconds(345);

        var alta = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, primero)).Producto!;
        await CatalogoParaEleventa.FijarElAltaAsync(db, c.Azul.Id, alta, primero);

        await using (var lectura = b.Contexto())
        {
            var azul = await lectura.Variantes.SingleAsync(v => v.Id == c.Azul.Id);
            // Al segundo, como el recibo «Alta inicial» de eleventa.
            Assert.Equal(("Pluma punto fino Azul", "7501234567890", Ahora), (azul.NombreEnEleventa, azul.CodigoDelAlta, azul.HoraDelAltaUtc));
            // Es del puente: no sube la versión ni vuelve a poner la variante en la bandeja.
            Assert.Equal(version, await lectura.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync());
            Assert.Empty(await BandejaAsync(lectura));
        }

        // Entre un intento y otro le agregan un código de fábrica que va antes por orden, y la renombran aquí.
        db.CodigosBarras.Add(new CodigoBarras { Codigo = "7500000000017", Origen = OrigenCodigo.Fabrica, PresentacionId = c.Pieza.Id });
        (await db.Productos.SingleAsync(p => p.Id == c.Pluma.Id)).Nombre = "Pluma fina";
        await db.SaveChangesAsync();
        var reintento = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora.AddHours(2))).Producto!;
        await CatalogoParaEleventa.FijarElAltaAsync(db, c.Azul.Id, reintento, Ahora.AddHours(2));

        // El reintento se reconoce a sí mismo: el mismo código primero, el mismo nombre y la misma hora (terminar el puente, sección 3.1).
        Assert.Equal(("7501234567890", "Pluma punto fino Azul", HoraMexico.ALocal(Ahora)), (reintento.Codigos[0], reintento.Nombre, reintento.CuandoLocal));
        Assert.Contains("7500000000017", reintento.Codigos);
        await using var despues = b.Contexto();
        Assert.Equal(Ahora, (await despues.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).HoraDelAltaUtc);
    }

    [Fact]
    public async Task Fijar_el_alta_sube_al_central_sin_mover_la_copia_ni_volver_a_encolar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // La roja, nueva: su alta entra al guardarla.
        var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        db.AddRange(roja, new Presentacion { VarianteId = roja.Id, Nombre = "Pieza", EsBase = true, Factor = Cantidad.Piezas(1) },
            new Precio { VarianteId = roja.Id, PrecioCentavos = 1200 });
        await db.SaveChangesAsync();
        await BandejaDelCentral.AplicarAsync(db, encendida: true);
        var version = await db.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync();
        db.PorSubir.RemoveRange(await db.PorSubir.ToListAsync());
        await db.SaveChangesAsync();

        // El primer intento de su alta.
        var alta = (await CatalogoParaEleventa.ArmarAsync(db, roja.Id, Ahora)).Producto!;
        await CatalogoParaEleventa.FijarElAltaAsync(db, roja.Id, alta, Ahora);

        await using var lectura = b.Contexto();
        // Las dos columnas suben (terminar el puente, respuesta 6 de la revisora), y la fila de la variante queda por subir.
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Variante), nameof(Variante.CodigoDelAlta)));
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Variante), nameof(Variante.HoraDelAltaUtc)));
        Assert.Contains(await lectura.PorSubir.Select(m => new { m.Tabla, m.Llave }).ToListAsync(),
            m => m.Tabla == "Variantes" && m.Llave == $"[\"{roja.Id.ToString().ToUpperInvariant()}\"]");
        // No van en la copia de las cajas: la versión no sube, y la variante no vuelve a la bandeja.
        Assert.Equal(version, await lectura.Secuencias.Where(s => s.Nombre == Secuencia.Catalogo).Select(s => s.Valor).SingleAsync());
        Assert.Single(await lectura.EnviosAEleventa.Where(e => e.VarianteId == roja.Id).ToListAsync());
    }

    [Fact]
    public async Task La_bandeja_dice_tambien_el_nombre_de_eleventa_cuando_es_otro()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };

        Assert.Equal("Producto «Pluma punto fino Azul»", await CatalogoParaEleventa.QueEsAsync(db, envio));
        (await db.Variantes.SingleAsync(v => v.Id == c.Azul.Id)).NombreEnEleventa = "PLUMA PF AZUL";
        await db.SaveChangesAsync();
        Assert.Equal("Producto «Pluma punto fino Azul (en eleventa: PLUMA PF AZUL)»", await CatalogoParaEleventa.QueEsAsync(db, envio));
    }

}
