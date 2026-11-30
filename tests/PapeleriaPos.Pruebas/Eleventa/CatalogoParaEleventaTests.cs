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
            db.CostosCapturados.Add(new CostoCapturado { VarianteId = otra, CostoUnitarioCentavos = 500, UsuarioId = Encargado.Id, FechaUtc = Ahora });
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
        // Sin el F11 emparejado, sin mayoreo: el mismo menudeo. Y sin costo conocido, vacío (no se toca el de eleventa).
        var sinMayoreo = (await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora)).Producto!;
        Assert.Equal((12m, (decimal?)null, (int?)null), (sinMayoreo.Mayoreo, sinMayoreo.Costo, sinMayoreo.ProductoId));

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

        var armado = await CatalogoParaEleventa.ArmarAsync(db, c.Azul.Id, Ahora);

        var p = armado.Producto!;
        Assert.Equal(345, p.ProductoId);
        Assert.Equal("Pluma punto fino Azul", p.Nombre);
        // El de fábrica primero: es el que lleva un alta.
        Assert.Equal(["7501234567890", "PLU-AZ"], p.Codigos);
        Assert.Equal(new DepartamentoParaEleventa(5, "Escritura"), p.Departamento);
        Assert.Equal((false, 1, 12m, 10m, 6.4m, true, false), (p.AGranel, p.Medida, p.Precio, p.Mayoreo, p.Costo, p.UsaInventario, p.DarDeBaja));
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
    public async Task Un_departamento_que_falta_alla_avisa_una_vez_y_un_codigo_distinto_queda_por_revisar()
    {
        var (b, c) = await TiendaAsync();
        await using var _ = b;
        await using var db = b.Contexto();
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = c.Azul.Id, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envio);

        var nota = await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(345, false, false, [], null, FaltaElDepartamento: true), Ahora);
        await db.SaveChangesAsync();
        var otraVez = await CatalogoParaEleventa.AlEntrarAsync(db, envio,
            new ProductoEnEleventa(345, false, false, [], null, FaltaElDepartamento: true, CodigoDistinto: "PLU-VIEJO"), Ahora);
        await db.SaveChangesAsync();

        Assert.Null(nota);
        Assert.Contains("PLU-VIEJO", otraVez);
        var aviso = await db.Avisos.SingleAsync(a => a.RetiradoUtc == null);
        Assert.Equal((ModulosDeAvisos.Eleventa.Clave, "Falta en eleventa el departamento «Escritura»"), (aviso.Modulo, aviso.Titulo));

        // Cuando ya se empareja, el aviso se quita.
        await CatalogoParaEleventa.AlEntrarAsync(db, envio, new ProductoEnEleventa(345, false, false, [], 5), Ahora);
        await db.SaveChangesAsync();
        Assert.False(await db.Avisos.AnyAsync(a => a.RetiradoUtc == null));
    }

    [Fact]
    public async Task Sin_que_el_pos_mande_no_se_pregunta_nada_mas()
    {
        var (b, _) = await TiendaAsync(posManda: false);
        await using var __ = b;
        await using var db = b.Contexto();

        Assert.False(await CatalogoParaEleventa.ElPosMandaAsync(db));
    }
}
