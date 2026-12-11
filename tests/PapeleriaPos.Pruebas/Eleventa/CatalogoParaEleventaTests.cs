using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;

namespace PapeleriaPos.Pruebas.Eleventa;

/// <summary>
/// Lo que une el catálogo del POS con el puente cuando el POS manda en él (central-catalogo-unico.md, paso A3): qué entra a la bandeja
/// (por la versión del catálogo y los costos capturados, uno pendiente por variante), cómo se arma lo que se le manda a eleventa y qué se
/// guarda al entrar. Sin Firebird: lo de eleventa está en <see cref="ProductoEnEleventaTests"/>.
/// </summary>
public class CatalogoParaEleventaTests
{
    private static readonly DateTime Ahora = new(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);

    /// <summary>Quien captura los costos.</summary>
    private static readonly Usuario Encargado = new() { Nombre = "Luis", NombreUsuario = "luis" };

    private static async Task<(BaseEnMemoria Base, CatalogoMinimo Catalogo)> TiendaAsync(bool posManda = true)
    {
        var b = await BaseEnMemoria.CrearAsync();
        var c = new CatalogoMinimo();
        await using var db = b.Contexto();
        c.Agregar(db);
        db.Precios.AddRange(new Precio { VarianteId = c.Azul.Id, PrecioCentavos = 1200 },
            new Precio { VarianteId = c.Azul.Id, CantidadMinima = Cantidad.Piezas(12), PrecioCentavos = 1000 });
        db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = c.Matriz.Id, ElPosMandaEnElCatalogo = posManda });
        db.Usuarios.Add(new Usuario { Id = Encargado.Id, Nombre = Encargado.Nombre, NombreUsuario = Encargado.NombreUsuario });
        await db.SaveChangesAsync();
        return (b, c);
    }

    private static Task<List<EnvioAEleventa>> BandejaAsync(PosDbContext db) =>
        db.EnviosAEleventa.AsNoTracking().Where(e => e.Tipo == TipoEnvioEleventa.Producto).ToListAsync();

    [Fact]
    public async Task La_primera_vez_entran_todas_y_luego_solo_lo_que_cambio()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        Guid otra;
        await using (var db = b.Contexto())
        {
            // Una segunda variante y un servicio, que no va a eleventa.
            var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
            var engargolado = new Producto { Nombre = "Engargolado", DepartamentoId = c.Escritura.Id, Tipo = TipoProducto.Servicio };
            db.AddRange(roja, engargolado, new Variante { ProductoId = engargolado.Id });
            await db.SaveChangesAsync();
            otra = roja.Id;
        }

        await using (var db = b.Contexto())
            Assert.Equal(2, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
        await using (var db = b.Contexto())
        {
            Assert.Equal(new[] { c.Azul.Id, otra }.Order(), (await BandejaAsync(db)).Select(e => e.VarianteId!.Value).Order());
            // Sin cambios no entra nada; y lo que ya espera no entra dos veces.
            Assert.Equal(0, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1300;
            await db.SaveChangesAsync();
            Assert.Equal(0, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
        }

        // Ya entraron: un cambio de precio pone otra vez solo esa variante, y un costo capturado también.
        await using (var db = b.Contexto())
        {
            foreach (var e in await db.EnviosAEleventa.ToListAsync())
                e.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1400;
            await db.SaveChangesAsync();
            Assert.Equal(1, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
            Assert.Equal(c.Azul.Id, (await BandejaAsync(db)).Single(e => e.Estado == EstadoEnvioEleventa.Pendiente).VarianteId);

            (await db.EnviosAEleventa.SingleAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente)).Estado = EstadoEnvioEleventa.Enviada;
            // Un costo capturado a mano después de encender (los de antes no cuentan: la marca nace al encender).
            db.CostosCapturados.Add(new CostoCapturado { VarianteId = otra, CostoUnitarioCentavos = 500, UsuarioId = Encargado.Id, FechaUtc = Ahora.AddMinutes(1) });
            await db.SaveChangesAsync();
            Assert.Equal(1, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
            Assert.Equal(otra, (await BandejaAsync(db)).Single(e => e.Estado == EstadoEnvioEleventa.Pendiente).VarianteId);
            Assert.Equal(0, await CatalogoParaEleventa.EncolarAsync(db, Ahora));
        }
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
        Assert.Equal(new DepartamentoParaEleventa(5, "Escritura", Activo: true), p.Departamento);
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
    public async Task Al_entrar_un_alta_se_guarda_su_numero_y_el_departamento_emparejado_pone_a_los_demas()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        Guid otra;
        await using (var db = b.Contexto())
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
            // Los demás productos de ese departamento van a la bandeja: el emparejado se les pone allá.
            Assert.Contains(await BandejaAsync(db), e => e.VarianteId == otra && e.Estado == EstadoEnvioEleventa.Pendiente);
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
    public async Task Un_departamento_emparejado_que_cambia_entra_a_la_bandeja()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        foreach (var e in await db.EnviosAEleventa.ToListAsync())
            e.Estado = EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();

        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura fina";
        await db.SaveChangesAsync();

        Assert.Equal(1, await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime));
        var envio = await db.EnviosAEleventa.SingleAsync(e => e.Estado == EstadoEnvioEleventa.Pendiente);
        Assert.Equal((TipoEnvioEleventa.Departamento, c.Escritura.Id), (envio.Tipo, envio.DepartamentoId!.Value));
        Assert.Equal(new DepartamentoParaEleventa(5, "Escritura fina"), await CatalogoParaEleventa.DepartamentoAsync(db, c.Escritura.Id));

        // Desactivado después de encender, entra (para borrarlo allá); los que ya lo estaban al encender, no.
        foreach (var e in await db.EnviosAEleventa.ToListAsync())
            e.Estado = EstadoEnvioEleventa.Enviada;
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Activo = false;
        await db.SaveChangesAsync();
        Assert.Equal(1, await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime));
    }

    [Fact]
    public async Task Manda_el_interruptor_de_la_sucursal_de_esta_instalacion()
    {
        var (b, c) = await TiendaAsync(posManda: false);
        await using var _ = b;
        await using var db = b.Contexto();
        // Otra sucursal en la base, con el POS mandando: no es la de esta instalación.
        var otra = new Sucursal { Clave = "S2", Nombre = "Sucursal 2" };
        db.Sucursales.Add(otra);
        db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = otra.Id, ElPosMandaEnElCatalogo = true });
        await IdentidadDeLaInstalacion.FijarAsync(db, c.Matriz.Id);
        await db.SaveChangesAsync();

        Assert.False(await CatalogoParaEleventa.ElPosMandaAsync(db));
        Assert.True(await TrastiendaEnElPiloto.CatalogoEnEleventaAsync(db, otra.Id, lecturaDeEleventa: true));

        (await db.ConfiguracionesSucursal.SingleAsync(x => x.SucursalId == c.Matriz.Id)).ElPosMandaEnElCatalogo = true;
        await db.SaveChangesAsync();
        Assert.True(await CatalogoParaEleventa.ElPosMandaAsync(db));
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
    public async Task La_primera_pasada_pone_todo_un_catalogo_grande_una_sola_vez()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using (var db = b.Contexto())
        {
            // Como la matriz: unos miles de productos.
            for (var i = 0; i < 3000; i++)
            {
                var producto = new Producto { Nombre = $"Producto {i}", DepartamentoId = c.Escritura.Id };
                var variante = new Variante { ProductoId = producto.Id };
                db.AddRange(producto, variante, new Precio { VarianteId = variante.Id, PrecioCentavos = 1000 + i });
            }
            await db.SaveChangesAsync();
        }

        await using var lectura = b.Contexto();
        var inicio = System.Diagnostics.Stopwatch.StartNew();
        var entraron = await CatalogoParaEleventa.EncolarAsync(lectura, Ahora);
        var tardo = inicio.Elapsed;

        Assert.Equal(3001, entraron);
        Assert.Equal(0, await CatalogoParaEleventa.EncolarAsync(lectura, Ahora));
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
    public async Task La_primera_vez_no_se_borran_los_departamentos_que_ya_estaban_desactivados()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var viejo = new Departamento { Nombre = "Viejo", Activo = false };
        db.Departamentos.Add(viejo);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "8", IdNuevo = viejo.Id });
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);

        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);

        var deptos = await db.EnviosAEleventa.Where(e => e.Tipo == TipoEnvioEleventa.Departamento).Select(e => e.DepartamentoId).ToListAsync();
        Assert.Equal([c.Escritura.Id], deptos.OfType<Guid>());
    }

    [Fact]
    public async Task Sin_que_el_pos_mande_no_se_pregunta_nada_mas()
    {
        var (b, _) = await TiendaAsync(posManda: false);
        await using var __ = b;
        await using var db = b.Contexto();

        Assert.False(await CatalogoParaEleventa.ElPosMandaAsync(db));
    }

    [Fact]
    public async Task Volver_a_encender_es_como_la_primera_vez()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        foreach (var e in await db.EnviosAEleventa.ToListAsync())
            e.Estado = EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();

        // Encendido: un costo capturado a mano, cuyo envío se descarta al apagar.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        db.CostosCapturados.Add(new CostoCapturado { VarianteId = c.Azul.Id, CostoUnitarioCentavos = 640, UsuarioId = Encargado.Id, FechaUtc = b.Reloj.GetUtcNow().UtcDateTime });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        Assert.Equal(6.4m, (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.CostoAMano);
        await CatalogoParaEleventa.SoltarAsync(db);
        await db.SaveChangesAsync();
        Assert.Null((await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.CostoAMano);

        // Apagado, se desactiva el departamento; se vuelve a encender.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Activo = false;
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);

        // Como la primera vez: el departamento que ya estaba desactivado no se borra allá, y el costo de antes no pisa el de eleventa.
        Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Departamento && e.Estado == EstadoEnvioEleventa.Pendiente));
        Assert.Null((await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!.CostoAMano);
    }

    [Fact]
    public async Task Se_borra_alla_al_pasar_de_activo_a_desactivado_y_no_por_tocar_uno_ya_desactivado()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var viejo = new Departamento { Nombre = "Viejo", Activo = false };
        db.Departamentos.Add(viejo);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "8", IdNuevo = viejo.Id });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        async Task<List<Guid>> BorradosAsync()
        {
            var r = await db.EnviosAEleventa.Where(e => e.Tipo == TipoEnvioEleventa.Departamento && e.Estado == EstadoEnvioEleventa.Pendiente)
                .Select(e => e.DepartamentoId!.Value).ToListAsync();
            foreach (var e in await db.EnviosAEleventa.ToListAsync())
                e.Estado = EstadoEnvioEleventa.Enviada;
            await db.SaveChangesAsync();
            return r;
        }
        async Task CambiarAsync(Action<Departamento> cambio, Guid id)
        {
            b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
            cambio(await db.Departamentos.SingleAsync(d => d.Id == id));
            await db.SaveChangesAsync();
            b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
            await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        }
        await BorradosAsync();

        // Al que ya estaba desactivado se le cambia el nombre o el margen: no se borra allá.
        await CambiarAsync(d => (d.Nombre, d.MargenMinimoCentesimas) = ("Viejo bueno", 2000), viejo.Id);
        Assert.Empty(await BorradosAsync());
        // Uno activo que se desactiva: sí, una vez; tocarlo después, ya no.
        await CambiarAsync(d => d.Activo = false, c.Escritura.Id);
        Assert.Equal([c.Escritura.Id], await BorradosAsync());
        await CambiarAsync(d => d.Nombre = "Escritura vieja", c.Escritura.Id);
        Assert.Empty(await BorradosAsync());
        // Se vuelve a activar (entra por el cambio) y se desactiva otra vez: se borra otra vez.
        await CambiarAsync(d => d.Activo = true, viejo.Id);
        Assert.Equal([viejo.Id], await BorradosAsync());
        await CambiarAsync(d => d.Activo = false, viejo.Id);
        Assert.Equal([viejo.Id], await BorradosAsync());
    }

    [Fact]
    public async Task El_aviso_de_un_departamento_que_no_se_pudo_renombrar_no_lo_quita_un_producto_que_entra()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id });
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura y dibujo profesional";
        var renombrar = new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Departamento, DepartamentoId = c.Escritura.Id, CreadoUtc = Ahora, Estado = EstadoEnvioEleventa.PorRevisar,
            Error = "El departamento «Escritura y dibujo profesional» tiene más de 20 letras.",
        };
        db.EnviosAEleventa.Add(renombrar);
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.AlQuedarDepartamentoAsync(db, renombrar);
        await db.SaveChangesAsync();

        // Un producto suyo entra en el emparejado (el 5, que allá sigue con el nombre de antes): el aviso se queda.
        var producto = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(producto);
        await CatalogoParaEleventa.AlEntrarAsync(db, producto, new ProductoEnEleventa(345, false, false, [], 5), Ahora);
        await db.SaveChangesAsync();
        Assert.True(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null && a.Texto.Contains("más de 20 letras")));

        // Con un nombre que cabe y su renombre ya puesto, sí se quita.
        (await db.Departamentos.SingleAsync(d => d.Id == c.Escritura.Id)).Nombre = "Escritura y dibujo";
        db.EnviosAEleventa.Add(new EnvioAEleventa
        {
            Tipo = TipoEnvioEleventa.Departamento, DepartamentoId = c.Escritura.Id, CreadoUtc = Ahora.AddMinutes(1), Estado = EstadoEnvioEleventa.Enviada,
        });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.AlEntrarAsync(db, producto, new ProductoEnEleventa(345, false, false, [], 5), Ahora);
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
    public async Task Al_apagar_cuenta_lo_que_no_llego_a_eleventa_y_lo_nuevo_que_se_queda_aqui()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // Sin haber encendido nunca, no se pierde nada.
        Assert.Equal(new CatalogoSinMandar(0, 0), await CatalogoParaEleventa.PendientesAsync(db));

        // La pluma azul ya está en eleventa; una roja, nueva aquí; un lápiz que eleventa tiene y quedó por revisar.
        var roja = new Variante { ProductoId = c.Pluma.Id, Descripcion = "Roja" };
        var lapiz = new Producto { Nombre = "Lápiz", DepartamentoId = c.Escritura.Id };
        var hb = new Variante { ProductoId = lapiz.Id };
        db.AddRange(roja, lapiz, hb);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "346", IdNuevo = hb.Id });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        foreach (var e in await db.EnviosAEleventa.ToListAsync())
            e.Estado = e.VarianteId == hb.Id ? EstadoEnvioEleventa.PorRevisar : EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();
        Assert.Equal(new CatalogoSinMandar(1, 0), await CatalogoParaEleventa.PendientesAsync(db));

        // Cambios después de la última vez que se puso en la bandeja (todavía sin ponerse) también se pierden; la roja no llegó.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        (await db.Precios.SingleAsync(p => p.VarianteId == c.Azul.Id && p.CantidadMinima == Cantidad.Piezas(1))).PrecioCentavos = 1500;
        (await db.EnviosAEleventa.SingleAsync(e => e.VarianteId == roja.Id)).Estado = EstadoEnvioEleventa.Pendiente;
        await db.SaveChangesAsync();
        Assert.Equal(new CatalogoSinMandar(2, 1), await CatalogoParaEleventa.PendientesAsync(db));
    }

    [Fact]
    public async Task Los_especiales_de_eleventa_no_entran_a_la_bandeja()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var sin = new Departamento { Nombre = "Sin departamento" };
        var comunes = new Departamento { Nombre = "Productos Comunes" };
        db.Departamentos.AddRange(sin, comunes);
        db.MapeosImportacion.AddRange(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "2", IdNuevo = sin.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "9", IdNuevo = comunes.Id });
        await db.SaveChangesAsync();
        Task<bool> DeEllosAsync() => db.EnviosAEleventa.AnyAsync(e => e.DepartamentoId == sin.Id || e.DepartamentoId == comunes.Id);

        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        Assert.False(await DeEllosAsync());
        // Desactivados aquí: allá no se borran.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        sin.Activo = comunes.Activo = false;
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        Assert.False(await DeEllosAsync());
    }

    [Fact]
    public async Task Un_departamento_desactivado_que_se_empareja_al_entrar_un_producto_no_se_borra_despues()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        // La pluma se quedó en un departamento que aquí está desactivado; el puente lo encontró allá (o lo creó) al mandarla.
        var viejo = new Departamento { Nombre = "Viejo", Activo = false };
        db.Departamentos.Add(viejo);
        (await db.Productos.SingleAsync(p => p.Id == c.Pluma.Id)).DepartamentoId = viejo.Id;
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        var envio = await db.EnviosAEleventa.FirstAsync(e => e.VarianteId == c.Azul.Id);
        await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(345, true, false, [], 8), Ahora);
        foreach (var e in await db.EnviosAEleventa.ToListAsync())
            e.Estado = EstadoEnvioEleventa.Enviada;
        await db.SaveChangesAsync();
        Assert.Equal("8", await db.MapeosImportacion.Where(m => m.Entidad == nameof(Departamento) && m.IdNuevo == viejo.Id).Select(m => m.IdOrigen).SingleAsync());

        // Cualquier cambio después (aquí, su nombre) no lo borra allá: no pasó de activo a desactivado.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        viejo.Nombre = "Viejo y olvidado";
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.DepartamentoId == viejo.Id && e.Estado == EstadoEnvioEleventa.Pendiente));
    }

    [Fact]
    public void El_emparejado_es_el_mas_bajo_que_siga_activo_alla()
    {
        Assert.Equal(6, CatalogoParaEleventa.EmparejadoActivo([9, 6, 7], id => id != 7));
        Assert.Equal(9, CatalogoParaEleventa.EmparejadoActivo([9, 6], id => id == 9));
        Assert.Null(CatalogoParaEleventa.EmparejadoActivo([9, 6], _ => false));
    }

    [Fact]
    public async Task El_aviso_de_un_especial_renombrado_se_quita_al_regresarle_su_nombre()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var comunes = new Departamento { Nombre = "Productos Comunes" };
        db.Departamentos.Add(comunes);
        db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "9", IdNuevo = comunes.Id });
        await db.SaveChangesAsync();
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);

        // Se renombró aquí: el puente no lo renombra allá, queda por revisar y avisa.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        comunes.Nombre = "Varios";
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        var envio = await db.EnviosAEleventa.SingleAsync(e => e.DepartamentoId == comunes.Id);
        (envio.Estado, envio.Error) = (EstadoEnvioEleventa.PorRevisar, "«Productos Comunes» es un departamento especial de eleventa");
        await CatalogoParaEleventa.AlQuedarDepartamentoAsync(db, envio);
        await db.SaveChangesAsync();
        Assert.True(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null));

        // Se le regresa su nombre: no entra a la bandeja y el aviso se quita.
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        comunes.Nombre = "Productos Comunes";
        await db.SaveChangesAsync();
        b.Reloj.Ahora = b.Reloj.Ahora.AddMinutes(1);
        await CatalogoParaEleventa.EncolarAsync(db, b.Reloj.GetUtcNow().UtcDateTime);
        Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.DepartamentoId == comunes.Id && e.Estado == EstadoEnvioEleventa.Pendiente));
        Assert.False(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null));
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

    [Fact]
    public async Task El_ensayo_no_cuenta_un_nombre_distinto_como_cambio()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        db.MapeosImportacion.AddRange(
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "345", IdNuevo = c.Azul.Id },
            new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Departamento), IdOrigen = "5", IdNuevo = c.Escritura.Id });
        (await db.CodigosBarras.SingleAsync()).Codigo = "PLU-AZ";
        await db.SaveChangesAsync();
        var e = new DatosEleventa
        {
            Departamentos = [new(5, "Escritura", true)],
            Productos = [new(345, "PLU-AZ", "PLUMA PF AZUL", 'U', 1, 6, 12, 0, 5, false)],
            Existencias = [],
            Promociones = [],
        };

        var ensayo = await CatalogoParaEleventa.EnsayoAsync(db, e);

        Assert.Equal(0, ensayo.Cambios);
    }
}
