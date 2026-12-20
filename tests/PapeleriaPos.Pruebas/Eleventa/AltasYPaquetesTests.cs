using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Usuarios;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Pruebas.Eleventa;

public class AltasYPaquetesTests
{
    private static readonly DateTime Ahora = new(2026, 12, 19, 18, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Clasificacion_de_Presentacion_Activa_y_ExistenciaInicialEleventa()
    {
        Assert.True(LoQueSubeAlCentral.Sube(typeof(Presentacion), nameof(Presentacion.Activa)));
        Assert.Contains(typeof(ExistenciaInicialEleventa), LoQueSubeAlCentral.NoViajan);
        Assert.Contains("20261219233222_AltasYPaquetesEnEleventa", MigracionesQueEscriben.Declaradas);
        Assert.True(TipoEnvioEleventa.ExistenciaInicial.SinTurno());
    }

    [Fact]
    public async Task BandejaDelCatalogo_encola_existente_solo_en_el_pos_al_editar_aunque_el_interruptor_este_apagado()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb(new InterruptorPrueba(daDeAlta: true, estado: EstadoDelInterruptor.Apagado));
        var prod = new Producto { Nombre = "Libreta", DepartamentoId = entorno.DepartamentoId };
        var varSoloPos = new Variante { ProductoId = prod.Id, UnidadBase = UnidadBase.Pieza };
        var basePres = new Presentacion { VarianteId = varSoloPos.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };
        db.AddRange(prod, varSoloPos, basePres);
        await db.SaveChangesAsync();

        // Quitar envíos del alta inicial para simular una variante que ya existía solo en el POS.
        db.EnviosAEleventa.RemoveRange(await db.EnviosAEleventa.ToListAsync());
        await db.SaveChangesAsync();

        var tracked = await db.Variantes.SingleAsync(v => v.Id == varSoloPos.Id);
        tracked.Descripcion = "Cuadro chico";
        await db.SaveChangesAsync();

        Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == varSoloPos.Id));
    }

    [Fact]
    public async Task NombreEnEleventa_es_editable_antes_del_primer_intento_y_queda_fijo_despues()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb();
        var catalogo = new RegistroCatalogo(db, lecturaDeEleventa: true, aEleventa: true);

        var prodId = await catalogo.GuardarAsync(new SolicitudGuardarProducto(
            entorno.DuenoId,
            entorno.SucursalId,
            new FichaProductoDto(
                null, "Pluma gel", entorno.DepartamentoId, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [
                    new VarianteFichaDto(
                        null, "Azul", UnidadBase.Pieza, true,
                        [new PresentacionFichaDto(null, "Pieza", Cantidad.Escala, true, [new CodigoFichaDto("7509999000011", OrigenCodigo.Fabrica)])],
                        [new PrecioFichaDto(null, Cantidad.Escala, 1500)],
                        NombreEnEleventa: "PLUMA GEL AZUL ELEVENTA")
                ])));

        var variante = await db.Variantes.SingleAsync(v => v.ProductoId == prodId);
        Assert.Equal("PLUMA GEL AZUL ELEVENTA", variante.NombreEnEleventa);

        // Validar > 255 letras.
        var fichaAntes = (await catalogo.FichaAsync(prodId, entorno.SucursalId, true))!;
        await Assert.ThrowsAsync<ArgumentException>(() => catalogo.GuardarAsync(new SolicitudGuardarProducto(
            entorno.DuenoId, entorno.SucursalId,
            fichaAntes with { Variantes = [fichaAntes.Variantes[0] with { NombreEnEleventa = new string('X', 256) }] })));

        // Validar caracteres de control.
        await Assert.ThrowsAsync<ArgumentException>(() => catalogo.GuardarAsync(new SolicitudGuardarProducto(
            entorno.DuenoId, entorno.SucursalId,
            fichaAntes with { Variantes = [fichaAntes.Variantes[0] with { NombreEnEleventa = "A\nB" }] })));

        // Después del primer intento (HoraDelAltaUtc fija), ya no se sobrescribe.
        variante.HoraDelAltaUtc = Ahora;
        await db.SaveChangesAsync();

        var fichaFija = (await catalogo.FichaAsync(prodId, entorno.SucursalId, true))!;
        Assert.True(fichaFija.Variantes[0].AltaIntentada);
        await catalogo.GuardarAsync(new SolicitudGuardarProducto(
            entorno.DuenoId, entorno.SucursalId,
            fichaFija with { Variantes = [fichaFija.Variantes[0] with { NombreEnEleventa = "OTRO NOMBRE" }] }));

        var despues = await db.Variantes.AsNoTracking().SingleAsync(v => v.Id == variante.Id);
        Assert.Equal("PLUMA GEL AZUL ELEVENTA", despues.NombreEnEleventa);
    }

    [Fact]
    public async Task AlEntrarAsync_encola_existencia_inicial_restando_lo_que_no_ha_llegado()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb();
        var prod = new Producto { Nombre = "Lápiz", DepartamentoId = entorno.DepartamentoId };
        var variante = new Variante { ProductoId = prod.Id, UnidadBase = UnidadBase.Pieza };
        var basePres = new Presentacion { VarianteId = variante.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };
        db.AddRange(prod, variante, basePres);
        db.Existencias.Add(new Existencia { SucursalId = entorno.SucursalId, VarianteId = variante.Id, Cantidad = Cantidad.Piezas(12) });

        // Recepción pendiente de +5 => sinLlegar = +5 => existencia inicial = 12 - 5 = 7.
        var envioRecepcion = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Recepcion, Estado = EstadoEnvioEleventa.Pendiente, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envioRecepcion);
        db.RecepcionesEnEleventa.Add(new RecepcionEleventaRenglon
        {
            EnvioId = envioRecepcion.Id,
            VarianteId = variante.Id,
            Cantidad = Cantidad.Piezas(5),
            CostoCentavos = 1000,
            MarcaUtc = Ahora,
        });

        var envioAlta = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = variante.Id, Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = Ahora };
        db.EnviosAEleventa.Add(envioAlta);
        await db.SaveChangesAsync();

        var err = await CatalogoParaEleventa.AlEntrarAsync(
            db, envioAlta, new ProductoEnEleventa(501, Alta: true, Baja: false, ["alta"], null, Nombre: "Lápiz"), Ahora);
        await db.SaveChangesAsync();

        Assert.Null(err);
        var inicial = await db.ExistenciasInicialesEnEleventa.SingleAsync(x => x.VarianteId == variante.Id);
        Assert.Equal(501, inicial.ProductoEleventa);
        Assert.Equal(Cantidad.Piezas(7), inicial.Cantidad);
    }

    [Fact]
    public async Task AlEntrarAsync_no_encola_existencia_inicial_cuando_no_fue_alta_o_da_cero_o_menos()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb();
        var prod = new Producto { Nombre = "Goma", DepartamentoId = entorno.DepartamentoId };
        var v1 = new Variante { ProductoId = prod.Id, UnidadBase = UnidadBase.Pieza, Descripcion = "Chica" };
        var v2 = new Variante { ProductoId = prod.Id, UnidadBase = UnidadBase.Pieza, Descripcion = "Grande" };
        db.AddRange(prod, v1, v2);
        db.Existencias.Add(new Existencia { SucursalId = entorno.SucursalId, VarianteId = v1.Id, Cantidad = Cantidad.Piezas(5) });
        db.Existencias.Add(new Existencia { SucursalId = entorno.SucursalId, VarianteId = v2.Id, Cantidad = Cantidad.Piezas(0) });
        var e1 = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = v1.Id, Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = Ahora };
        var e2 = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Producto, VarianteId = v2.Id, Estado = EstadoEnvioEleventa.Enviada, CreadoUtc = Ahora };
        db.EnviosAEleventa.AddRange(e1, e2);
        await db.SaveChangesAsync();

        await CatalogoParaEleventa.AlEntrarAsync(db, e1, new ProductoEnEleventa(601, Alta: false, Baja: false, [], null, Nombre: "Goma Chica"), Ahora);
        await CatalogoParaEleventa.AlEntrarAsync(db, e2, new ProductoEnEleventa(602, Alta: true, Baja: false, ["alta"], null, Nombre: "Goma Grande"), Ahora);
        await db.SaveChangesAsync();

        Assert.Empty(await db.ExistenciasInicialesEnEleventa.ToListAsync());
    }

    [Fact]
    public async Task CuantasHay_al_dar_de_alta_funciona_con_interruptor_apagado_y_no_crea_recepcion()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb(new InterruptorPrueba(daDeAlta: true, estado: EstadoDelInterruptor.Apagado));
        var catalogo = new RegistroCatalogo(db, lecturaDeEleventa: true, aEleventa: true);

        var prodId = await catalogo.GuardarAsync(new SolicitudGuardarProducto(
            entorno.DuenoId,
            entorno.SucursalId,
            new FichaProductoDto(
                null, "Resaltador", entorno.DepartamentoId, null, TipoProducto.Mercancia, Impuesto.Iva16, null, true, false,
                [
                    new VarianteFichaDto(
                        null, "", UnidadBase.Pieza, true,
                        [new PresentacionFichaDto(null, "Pieza", Cantidad.Escala, true, [new CodigoFichaDto("7509999000022", OrigenCodigo.Fabrica)])],
                        [new PrecioFichaDto(null, Cantidad.Escala, 2000)],
                        CostoCentavos: 1000,
                        HayMilesimas: Cantidad.Piezas(8).Milesimas)
                ])));

        var variante = await db.Variantes.SingleAsync(v => v.ProductoId == prodId);
        var existencia = await db.Existencias.SingleAsync(e => e.SucursalId == entorno.SucursalId && e.VarianteId == variante.Id);
        Assert.Equal(Cantidad.Piezas(8), existencia.Cantidad);
        Assert.False(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion));
        Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == variante.Id));
    }

    [Fact]
    public async Task ConversionDeCaja_oculta_presentacion_mueve_codigos_ligas_borradores_y_cajas_cerradas()
    {
        using var entorno = await EntornoPrueba.CrearAsync();
        await using var db = entorno.AbrirDb(new InterruptorPrueba(daDeAlta: true, estado: EstadoDelInterruptor.Prendido));
        var proveedor = new Proveedor { Nombre = "Proveedor prueba" };
        var prod = new Producto { Nombre = "Color madera", DepartamentoId = entorno.DepartamentoId };
        var pieza = new Variante { ProductoId = prod.Id, UnidadBase = UnidadBase.Pieza };
        var pBase = new Presentacion { VarianteId = pieza.Id, Nombre = "Pieza", Factor = Cantidad.Piezas(1), EsBase = true };
        var pCaja = new Presentacion { VarianteId = pieza.Id, Nombre = "Caja de 12", Factor = Cantidad.Piezas(12), EsBase = false };
        var codigoCaja = new CodigoBarras { PresentacionId = pCaja.Id, Codigo = "7509999000033", Origen = OrigenCodigo.Fabrica };
        var liga = new LigaProveedor { ProveedorId = proveedor.Id, PresentacionId = pCaja.Id, Clave = "CM-12" };
        var borrador = new Compra { SucursalId = entorno.SucursalId, ProveedorId = proveedor.Id, RecibioId = entorno.DuenoId, AbiertaUtc = Ahora };
        var renglon = new CompraRenglon { CompraId = borrador.Id, VarianteId = pieza.Id, PresentacionId = pCaja.Id, Cantidad = Cantidad.Piezas(3), CantidadBase = Cantidad.Piezas(36) };
        db.AddRange(proveedor, prod, pieza, pBase, pCaja, codigoCaja, liga, borrador, renglon);
        db.Precios.Add(new Precio { VarianteId = pieza.Id, CantidadMinima = Cantidad.Piezas(1), PrecioCentavos = 500 });
        db.Existencias.Add(new Existencia { SucursalId = entorno.SucursalId, VarianteId = pieza.Id, Cantidad = Cantidad.Piezas(30), CostoCentavos = 15000 });
        await db.SaveChangesAsync();

        var conversion = new ConversionDeCaja(db, lecturaDeEleventa: true, escribeAEleventa: true);
        // Sin precio propio ni precio capturado: falla.
        await Assert.ThrowsAsync<ArgumentException>(() => conversion.ConvertirAsync(entorno.DuenoId, entorno.SucursalId, pCaja.Id, "COLOR MADERA CAJA 12", null, 0));

        var res = await conversion.ConvertirAsync(entorno.DuenoId, entorno.SucursalId, pCaja.Id, "COLOR MADERA CAJA 12", 5500, cajasCerradas: 2);

        Assert.Equal(2, res.CajasCerradasMovidas);
        Assert.Equal(1, res.BorradoresActualizados);
        Assert.False(res.QuedoEnNegativo);

        var cajaDespues = await db.Presentaciones.AsNoTracking().SingleAsync(p => p.Id == pCaja.Id);
        Assert.False(cajaDespues.Activa);

        var codDespues = await db.CodigosBarras.AsNoTracking().SingleAsync(c => c.Id == codigoCaja.Id);
        Assert.Equal(res.PresentacionBase.Id, codDespues.PresentacionId);

        var ligaDespues = await db.LigasProveedor.AsNoTracking().SingleAsync(l => l.Id == liga.Id);
        Assert.Equal(res.PresentacionBase.Id, ligaDespues.PresentacionId);

        var renglonDespues = await db.ComprasRenglones.AsNoTracking().SingleAsync(r => r.Id == renglon.Id);
        Assert.Equal(res.Variante.Id, renglonDespues.VarianteId);
        Assert.Equal(res.PresentacionBase.Id, renglonDespues.PresentacionId);

        var exPieza = await db.Existencias.AsNoTracking().SingleAsync(e => e.SucursalId == entorno.SucursalId && e.VarianteId == pieza.Id);
        var exCaja = await db.Existencias.AsNoTracking().SingleAsync(e => e.SucursalId == entorno.SucursalId && e.VarianteId == res.Variante.Id);
        Assert.Equal(Cantidad.Piezas(6), exPieza.Cantidad);
        Assert.Equal(Cantidad.Piezas(2), exCaja.Cantidad);

        // Se encoló la apertura al revés en eleventa.
        Assert.True(await db.EnviosAEleventa.AnyAsync(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete));

        // Editar la ficha de la pieza no borra ni choca con la caja oculta.
        var catalogo = new RegistroCatalogo(db, lecturaDeEleventa: true, aEleventa: true);
        var ficha = (await catalogo.FichaAsync(prod.Id, entorno.SucursalId, true))!;
        Assert.DoesNotContain(ficha.Variantes.Single(v => v.Id == pieza.Id).Presentaciones, x => x.Id == pCaja.Id);
        await catalogo.GuardarAsync(new SolicitudGuardarProducto(entorno.DuenoId, entorno.SucursalId, ficha));
        Assert.NotNull(await db.Presentaciones.AsNoTracking().SingleOrDefaultAsync(p => p.Id == pCaja.Id));
    }

    private sealed class InterruptorPrueba(bool daDeAlta, EstadoDelInterruptor estado) : IInterruptorConEleventa
    {
        public bool DaDeAlta => daDeAlta;
        public EstadoDelInterruptor Estado => estado;
        public string NoSeGuardo() => "El interruptor con eleventa está apagado.";
        public void Guardo() { }
    }

    private sealed class EntornoPrueba : IDisposable
    {
        private readonly string _ruta;
        public Guid SucursalId { get; private set; }
        public Guid DepartamentoId { get; private set; }
        public Guid DuenoId { get; private set; }

        private EntornoPrueba(string ruta) => _ruta = ruta;

        public static async Task<EntornoPrueba> CrearAsync()
        {
            var ruta = Path.Combine(Path.GetTempPath(), $"tpv-pr5-{Guid.NewGuid():N}.db");
            var entorno = new EntornoPrueba(ruta);
            await using var db = entorno.AbrirDb();
            await db.Database.MigrateAsync();
            var sucursal = new Sucursal { Nombre = "Matriz", Clave = "M" };
            var departamento = new Departamento { Nombre = "Papelería" };
            var dueno = new Usuario { Nombre = "Dueño", NombreUsuario = "dueno", Rol = Rol.Dueno, Activo = true, SucursalId = sucursal.Id };
            db.AddRange(sucursal, departamento, dueno);
            db.PermisosUsuario.AddRange(
                new PermisoUsuario { UsuarioId = dueno.Id, Accion = AccionControlada.EditarCatalogo, Nivel = NivelPermiso.Permitido },
                new PermisoUsuario { UsuarioId = dueno.Id, Accion = AccionControlada.AgregarInventario, Nivel = NivelPermiso.Permitido },
                new PermisoUsuario { UsuarioId = dueno.Id, Accion = AccionControlada.VerUtilidad, Nivel = NivelPermiso.Permitido });
            await db.SaveChangesAsync();
            await IdentidadDeLaInstalacion.FijarAsync(db, sucursal.Id);
            (entorno.SucursalId, entorno.DepartamentoId, entorno.DuenoId) = (sucursal.Id, departamento.Id, dueno.Id);
            return entorno;
        }

        public PosDbContext AbrirDb(IInterruptorConEleventa? interruptor = null)
        {
            var opts = new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={_ruta}").Options;
            var db = new PosDbContext(opts) { Interruptor = interruptor };
            return db;
        }

        public void Dispose()
        {
            try
            {
                if (File.Exists(_ruta)) File.Delete(_ruta);
                if (File.Exists(_ruta + "-wal")) File.Delete(_ruta + "-wal");
                if (File.Exists(_ruta + "-shm")) File.Delete(_ruta + "-shm");
            }
            catch { }
        }
    }
}
