using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Importacion;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Eleventa;

public class AbrirPaqueteConEleventaTests
{
    private static async Task<(Guid Sucursal, Guid Usuario, Variante Paquete, Variante Pieza)> PrepararAsync(PosDbContext db,
        bool mapearPaquete = true, bool mapearPieza = true)
    {
        var minimo = new CatalogoMinimo();
        minimo.Agregar(db);
        var sucursal = minimo.Matriz.Id;
        var usuario = new PapeleriaPos.Nucleo.Usuarios.Usuario { Nombre = "Dueño", NombreUsuario = "dueno", Rol = PapeleriaPos.Nucleo.Usuarios.Rol.Dueno, SucursalId = null };
        db.Usuarios.Add(usuario);
        db.PermisosUsuario.Add(new PermisoUsuario { UsuarioId = usuario.Id, Accion = AccionControlada.AbrirPaquete, Nivel = NivelPermiso.Permitido });
        var depto = minimo.Escritura.Id;

        var prodPaquete = new Producto { Nombre = "Caja lápices", DepartamentoId = depto, Tipo = TipoProducto.Mercancia };
        var paquete = new Variante { ProductoId = prodPaquete.Id, Descripcion = "Caja 12", Activa = true };
        var prodPieza = new Producto { Nombre = "Lápiz HB", DepartamentoId = depto, Tipo = TipoProducto.Mercancia };
        var pieza = new Variante { ProductoId = prodPieza.Id, Descripcion = "Pieza", Activa = true };
        db.Productos.AddRange(prodPaquete, prodPieza);
        db.Variantes.AddRange(paquete, pieza);
        db.Existencias.AddRange(
            new Existencia { SucursalId = sucursal, VarianteId = paquete.Id, Cantidad = Cantidad.Unidades(5) },
            new Existencia { SucursalId = sucursal, VarianteId = pieza.Id, Cantidad = Cantidad.Unidades(10) });
        if (mapearPaquete)
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "101", IdNuevo = paquete.Id });
        if (mapearPieza)
            db.MapeosImportacion.Add(new MapeoImportacion { Origen = "eleventa", Entidad = nameof(Variante), IdOrigen = "102", IdNuevo = pieza.Id });
        if (!await db.Set<PapeleriaPos.Nucleo.Configuracion.EstaInstalacion>().AnyAsync())
            db.Set<PapeleriaPos.Nucleo.Configuracion.EstaInstalacion>().Add(new PapeleriaPos.Nucleo.Configuracion.EstaInstalacion { Id = PapeleriaPos.Nucleo.Configuracion.EstaInstalacion.Unica, SucursalId = sucursal });
        await db.SaveChangesAsync();
        // Los productos sembrados en la prueba no deben dejar envíos de catálogo pendientes de antes de abrir el paquete.
        db.EnviosAEleventa.RemoveRange(await db.EnviosAEleventa.ToListAsync());
        await db.SaveChangesAsync();
        return (sucursal, usuario.Id, paquete, pieza);
    }

    [Fact]
    public async Task ConElInterruptorApagado_LanzaInterruptorApagado()
    {
        await using var basePrueba = await BaseEnMemoria.CrearAsync();
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Apagado, daDeAlta: true);
        await using var db = basePrueba.ContextoCon(interruptor);
        var (sucursal, usuario, paquete, pieza) = await PrepararAsync(db);

        var registro = new RegistroAperturas(db, lecturaDeEleventa: true, escribeAEleventa: true);
        await Assert.ThrowsAsync<InterruptorApagado>(() => registro.AbrirAsync(new SolicitudAbrirPaquete(
            usuario, sucursal, paquete.Id, 1_000, pieza.Id, 12_000)));
        Assert.Empty(await db.AperturasPaquete.ToListAsync());
        Assert.Empty(await db.EnviosAEleventa.ToListAsync());
    }

    [Fact]
    public async Task ConElInterruptorPrendido_EncolaAperturaYEsperaAltaSiFalta()
    {
        await using var basePrueba = await BaseEnMemoria.CrearAsync();
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Prendido, daDeAlta: true);
        await using var db = basePrueba.ContextoCon(interruptor);
        var (sucursal, usuario, paquete, pieza) = await PrepararAsync(db, mapearPaquete: true, mapearPieza: false);

        var registro = new RegistroAperturas(db, lecturaDeEleventa: true, escribeAEleventa: true);
        await registro.AbrirAsync(new SolicitudAbrirPaquete(usuario, sucursal, paquete.Id, 2_000, pieza.Id, 24_000));

        var exPaquete = await db.Existencias.SingleAsync(e => e.VarianteId == paquete.Id);
        var exPieza = await db.Existencias.SingleAsync(e => e.VarianteId == pieza.Id);
        Assert.Equal(Cantidad.Unidades(3), exPaquete.Cantidad);
        Assert.Equal(Cantidad.Unidades(34), exPieza.Cantidad);

        var envio = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete);
        var apertura = await db.AperturasEnEleventa.SingleAsync(a => a.EnvioId == envio.Id);
        Assert.Equal(101, apertura.ProductoOrigenEleventa);
        Assert.Null(apertura.ProductoDestinoEleventa);
        Assert.Equal(Cantidad.Unidades(2), apertura.CantidadOrigen);
        Assert.Equal(Cantidad.Unidades(24), apertura.CantidadDestino);

        // El alta de la pieza se encoló automáticamente.
        var altaPieza = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.Producto && e.VarianteId == pieza.Id);
        Assert.Equal(EstadoEnvioEleventa.Pendiente, altaPieza.Estado);

        // Mientras espera el alta, ArmarAsync regresa Espera.
        var armada = await AperturasParaEleventa.ArmarAsync(db, envio);
        Assert.Null(armada.Apertura);
        Assert.StartsWith(AperturasParaEleventa.EsperaElAlta, armada.Espera);

        // Sostiene «Terminando de mandar» junto con el alta que espera.
        var (faltan, _) = await InterruptorConEleventa.LoQueSostieneAsync(db, sinLeerDesdeUtc: null);
        Assert.Equal(2, faltan);
    }

    [Fact]
    public async Task ArmarYAlQuedar_GuardaAjustesYLosReconoceKardexDelPos()
    {
        await using var basePrueba = await BaseEnMemoria.CrearAsync();
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Prendido, daDeAlta: true);
        await using var db = basePrueba.ContextoCon(interruptor);
        var (sucursal, usuario, paquete, pieza) = await PrepararAsync(db, mapearPaquete: true, mapearPieza: true);

        var registro = new RegistroAperturas(db, lecturaDeEleventa: true, escribeAEleventa: true);
        await registro.AbrirAsync(new SolicitudAbrirPaquete(usuario, sucursal, paquete.Id, 1_000, pieza.Id, 12_000));

        var envio = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete);
        var armada = await AperturasParaEleventa.ArmarAsync(db, envio);
        Assert.NotNull(armada.Apertura);
        Assert.Equal(101, armada.Apertura!.ProductoOrigenId);
        Assert.Equal(1m, armada.Apertura.CantidadOrigen);
        Assert.Equal(102, armada.Apertura.ProductoDestinoId);
        Assert.Equal(12m, armada.Apertura.CantidadDestino);

        envio.Estado = EstadoEnvioEleventa.Enviada;
        await AperturasParaEleventa.AlQuedarAsync(db, envio, new AperturaEnEleventa(AjusteOrigenId: 501, AjusteDestinoId: 502, YaEstaba: false));
        await db.SaveChangesAsync();

        var leido = new KardexDeEleventa.Leido(new Dictionary<int, decimal>(),
        [
            new KardexDeEleventa.Renglon(1, 101, armada.Apertura.MarcaLocal, -1m, Ajuste: 501, Recibo: null, Venta: null, Transferencia: null),
            new KardexDeEleventa.Renglon(2, 102, armada.Apertura.MarcaLocal, 12m, Ajuste: 502, Recibo: null, Venta: null, Transferencia: null),
        ]);
        var delPos = await KardexDeEleventa.DelPosAsync(db, leido);
        Assert.Contains(501, delPos.Ajustes);
        Assert.Contains(502, delPos.Ajustes);
    }

    [Fact]
    public async Task PorRevisar_NoSostieneTerminandoDeMandarYPoneAviso()
    {
        await using var basePrueba = await BaseEnMemoria.CrearAsync();
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Prendido, daDeAlta: true);
        await using var db = basePrueba.ContextoCon(interruptor);
        var (sucursal, usuario, paquete, pieza) = await PrepararAsync(db);

        var registro = new RegistroAperturas(db, lecturaDeEleventa: true, escribeAEleventa: true);
        await registro.AbrirAsync(new SolicitudAbrirPaquete(usuario, sucursal, paquete.Id, 1_000, pieza.Id, 12_000));

        var envio = await db.EnviosAEleventa.SingleAsync(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete);
        envio.Estado = EstadoEnvioEleventa.PorRevisar;
        envio.Error = "Eleventa ya no tiene el paquete.";
        await AperturasParaEleventa.AlQuedarAsync(db, envio, null);
        await db.SaveChangesAsync();

        var (faltan, _) = await InterruptorConEleventa.LoQueSostieneAsync(db, sinLeerDesdeUtc: null);
        Assert.Equal(0, faltan);

        var avisos = await db.Avisos.Where(a => a.SucursalId == sucursal && a.Clave == AperturasParaEleventa.ClaveDelAviso + envio.Id).ToListAsync();
        Assert.Single(avisos);
    }

    [Fact]
    public async Task MismoId_NoRepiteAperturaNiEnvioAEleventa()
    {
        await using var basePrueba = await BaseEnMemoria.CrearAsync();
        var interruptor = new InterruptorDePrueba(EstadoDelInterruptor.Prendido, daDeAlta: true);
        await using var db = basePrueba.ContextoCon(interruptor);
        var (sucursal, usuario, paquete, pieza) = await PrepararAsync(db);

        var registro = new RegistroAperturas(db, lecturaDeEleventa: true, escribeAEleventa: true);
        var id = Ids.Nuevo();
        var solicitud = new SolicitudAbrirPaquete(usuario, sucursal, paquete.Id, 1_000, pieza.Id, 12_000, id);
        var primera = await registro.AbrirAsync(solicitud);
        var segunda = await registro.AbrirAsync(solicitud);

        Assert.Equal(primera, segunda);
        Assert.Equal(Cantidad.Unidades(4), (await db.Existencias.SingleAsync(e => e.VarianteId == paquete.Id)).Cantidad);
        Assert.Equal(Cantidad.Unidades(22), (await db.Existencias.SingleAsync(e => e.VarianteId == pieza.Id)).Cantidad);
        Assert.Equal(1, await db.AperturasPaquete.CountAsync(a => a.Id == id));
        Assert.Equal(1, await db.EnviosAEleventa.CountAsync(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete && e.AperturaPaqueteId == id));
        Assert.Equal(1, await db.AperturasEnEleventa.CountAsync());
        await Assert.ThrowsAsync<SolicitudDistinta>(() => registro.AbrirAsync(solicitud with { CantidadMilesimas = 2_000, CantidadDestinoMilesimas = 24_000 }));
    }

    [Fact]
    public void ClasificacionYPantalla_IncluyenAbrirPaquete()
    {
        Assert.Contains(TareaInventario.Paquete, PaginasDeAtras.Reciben);
        Assert.Equal("Abrir un paquete", TextosDelInterruptor.NombreDe(PantallaDelInterruptor.AbrirPaquete));
        Assert.Equal(AccionControlada.AbrirPaquete, TextosDelInterruptor.PermisoDe(PantallaDelInterruptor.AbrirPaquete));
        Assert.True(TipoEnvioEleventa.AperturaDePaquete.SinTurno());
        Assert.False(LoQueSubeAlCentral.Viaja(typeof(AperturaEleventa)));
        Assert.Contains("20261219231310_AperturaPaqueteEnEleventa", MigracionesQueEscriben.Declaradas);
    }
}
