using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Pruebas.Datos;

/// <summary>
/// El nombre del documento no queda en la bitácora ni en las autorizaciones (revisión del PR #286, puntos 4 y 5): lo que guardó una
/// versión de antes se limpia una vez, y lo que manda una caja de antes se limpia al llegar. El cambio de precio de un producto, con
/// el mismo formato, no se toca.
/// </summary>
public sealed class SinNombreDeDocumentoTests : IAsyncLifetime
{
    private BaseEnMemoria _base = null!;
    private readonly Guid _matriz = Guid.NewGuid();
    private readonly Guid _otra = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        _base = await BaseEnMemoria.CrearAsync();
        await using var db = _base.Contexto();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
    }

    public async Task DisposeAsync() => await _base.DisposeAsync();

    private TrabajoImpresion Trabajo(string documento, Guid? sucursal = null) => new()
    {
        SucursalId = sucursal ?? _matriz, CajaId = Guid.NewGuid(), Pc = "CAJA1", Cola = "Cola", Documento = documento,
        ImpresoUtc = new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Utc), Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "{}",
    };

    private Bitacora Renglon(string detalle, Guid? ventaId = null, AccionControlada accion = AccionControlada.CambiarPrecio) => new()
    {
        SucursalId = _matriz, Accion = accion, Detalle = detalle, VentaId = ventaId, FechaUtc = DateTime.UtcNow,
    };

    [Fact]
    public async Task Lo_que_guardo_una_version_de_antes_se_limpia_una_vez_y_lo_de_un_producto_no()
    {
        var tesis = Trabajo("Tesis.pdf");
        var dosVeces = new[] { Trabajo("Recibo CFE.pdf"), Trabajo("Recibo CFE.pdf") };
        var deOtra = Trabajo("Pluma azul", _otra);
        await using (var db = _base.Contexto())
        {
            db.AddRange([tesis, .. dosVeces, deOtra]);
            await db.SaveChangesAsync();
            db.Bitacora.AddRange(
                Renglon("Precio de «Tesis.pdf»: $10.00 → $8.00. Motivo: cliente frecuente"),
                Renglon("Autorización negada: Precio de «Tesis.pdf»: $10.00 → $8.00"),
                Renglon("Precio de 2 impresiones («Recibo CFE.pdf» y 1 más): $20.00 → $15.00"),
                // Un producto: con su venta, o de un nombre que en esta sucursal no es un documento.
                Renglon("Precio de «Tesis.pdf»: $10.00 → $8.00", ventaId: Guid.NewGuid()),
                Renglon("Precio de «Pluma azul»: $12.00 → $10.00"),
                Renglon("Descuento de «Tesis.pdf»", accion: AccionControlada.Descuento));
            db.Autorizaciones.Add(new Autorizacion
            {
                Accion = AccionControlada.CambiarPrecio, SucursalId = _matriz, Detalle = "Precio de «Tesis.pdf»: $10.00 → $8.00",
                CreadaUtc = DateTime.UtcNow, VenceUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
            // Como una base que viene de una versión de antes: la limpieza no ha corrido (la base nueva ya la trae hecha).
            await db.Secuencias.Where(s => s.Nombre == "limpieza:documento-en-textos").ExecuteDeleteAsync();
        }

        await using (var db = _base.Contexto())
        {
            Assert.Equal(4, await SinNombreDeDocumento.LimpiarLoGuardadoAsync(db));
            Assert.Equal(0, await SinNombreDeDocumento.LimpiarLoGuardadoAsync(db));
        }

        await using (var db = _base.Contexto())
        {
            var n = tesis.NumeroDelDia;
            Assert.NotNull(n);
            Assert.Equal(
            [
                $"Autorización negada: Precio de «Impresión {n}»: $10.00 → $8.00",
                "Descuento de «Tesis.pdf»",
                "Precio de 2 impresiones (una impresión y 1 más): $20.00 → $15.00",
                $"Precio de «Impresión {n}»: $10.00 → $8.00. Motivo: cliente frecuente",
                "Precio de «Pluma azul»: $12.00 → $10.00",
                "Precio de «Tesis.pdf»: $10.00 → $8.00",
            ], (await db.Bitacora.Select(b => b.Detalle).ToListAsync()).Order(StringComparer.Ordinal));
            Assert.Equal($"Precio de «Impresión {n}»: $10.00 → $8.00", await db.Autorizaciones.Select(a => a.Detalle).SingleAsync());
        }
    }

    /// <summary>Una caja de antes manda el detalle con el nombre: la autorización negada se guarda ya sin él.</summary>
    [Fact]
    public async Task Lo_que_manda_una_caja_de_antes_se_guarda_sin_el_nombre()
    {
        var tesis = Trabajo("Tesis.pdf");
        await using (var db = _base.Contexto())
        {
            db.Add(tesis);
            await db.SaveChangesAsync();
        }

        await using (var db = _base.Contexto())
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ServicioControl(db).AutorizarAsync(AccionControlada.CambiarPrecio, _matriz, null,
                Guid.NewGuid(), "nadie", "0000", 200, "Precio de «Tesis.pdf»: $10.00 → $8.00"));

        await using (var db = _base.Contexto())
        {
            Assert.Equal($"Autorización negada: Precio de «Impresión {tesis.NumeroDelDia}»: $10.00 → $8.00",
                await db.Bitacora.Select(b => b.Detalle).SingleAsync());
            Assert.Equal("Precio de «Pluma azul»: $12.00 → $10.00",
                await SinNombreDeDocumento.LimpiarAsync(db, _matriz, AccionControlada.CambiarPrecio, "Precio de «Pluma azul»: $12.00 → $10.00"));
        }
    }

    /// <summary>
    /// Lo que llega de contingencia con su venta es el precio de un producto: no se toca, aunque se llame como un documento (revisión
    /// del #287). Sin venta (una autorización que se negó en la caja), sí se limpia. Los dos, con «subió sin conexión» al final.
    /// </summary>
    [Fact]
    public async Task Lo_de_contingencia_con_su_venta_no_se_toca()
    {
        var tesis = Trabajo("Tesis.pdf");
        var caja = new Caja { SucursalId = _matriz, Nombre = "Caja de prueba", Serie = "Q" };
        await using (var db = _base.Contexto())
        {
            db.Add(tesis);
            db.Add(caja);
            await db.SaveChangesAsync();
        }
        const string Detalle = "Precio de «Tesis.pdf»: $10.00 → $8.00";
        BitacoraContingenciaDto Renglon(Guid? venta, ResultadoBitacora resultado) => new(Guid.NewGuid(), _matriz, caja.Id, null,
            AccionControlada.CambiarPrecio, Detalle, 200, null, resultado, _base.Reloj.GetUtcNow().UtcDateTime, venta);
        var (conVenta, sinVenta) = (Renglon(Guid.NewGuid(), ResultadoBitacora.Hecho), Renglon(null, ResultadoBitacora.Negado));

        await using (var db = _base.Contexto())
        {
            await new ServicioControl(db).RegistrarDeContingenciaAsync(conVenta, caja.Id);
            await new ServicioControl(db).RegistrarDeContingenciaAsync(sinVenta, caja.Id);
        }

        await using (var db = _base.Contexto())
        {
            Assert.Equal(Detalle + RevisionDeLaBandeja.SubioSinConexion, await db.Bitacora.Where(b => b.Id == conVenta.Id).Select(b => b.Detalle).SingleAsync());
            Assert.Equal($"Precio de «Impresión {tesis.NumeroDelDia}»: $10.00 → $8.00{RevisionDeLaBandeja.SubioSinConexion}",
                await db.Bitacora.Where(b => b.Id == sinVenta.Id).Select(b => b.Detalle).SingleAsync());
        }
    }

    /// <summary>
    /// El servicio y las Herramientas pueden preparar la base a la vez: la marca se vuelve a leer dentro de la transacción, así que solo
    /// uno limpia y nadie choca al agregarla (revisión del #287).
    /// </summary>
    [Fact]
    public async Task Dos_que_limpian_a_la_vez_no_chocan()
    {
        var ruta = Path.Combine(Path.GetTempPath(), $"sin-nombre-{Guid.NewGuid():N}.db");
        var cadena = $"Data Source={ruta}";
        try
        {
            await using (var db = new PosDbContext(BaseDeDatos.Opciones(cadena)))
            {
                await BaseDeDatos.PrepararAsync(db);
                await db.Database.OpenConnectionAsync();
                await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
                db.Add(Trabajo("Tesis.pdf"));
                db.Bitacora.Add(Renglon("Precio de «Tesis.pdf»: $10.00 → $8.00"));
                await db.SaveChangesAsync();
                await db.Secuencias.Where(x => x.Nombre == "limpieza:documento-en-textos").ExecuteDeleteAsync();
            }

            async Task<int> LimpiarAsync()
            {
                await using var db = new PosDbContext(BaseDeDatos.Opciones(cadena));
                return await SinNombreDeDocumento.LimpiarLoGuardadoAsync(db);
            }
            var cambiados = await Task.WhenAll(Task.Run(LimpiarAsync), Task.Run(LimpiarAsync), Task.Run(LimpiarAsync));

            Assert.Equal(1, cambiados.Sum());
            await using var lectura = new PosDbContext(BaseDeDatos.Opciones(cadena));
            Assert.Equal(1, await lectura.Secuencias.CountAsync(x => x.Nombre == "limpieza:documento-en-textos"));
        }
        finally
        {
            ArchivosDePrueba.BorrarBase(ruta);
        }
    }

    /// <summary>
    /// En lo que manda la caja solo cuenta una impresión por cobrar (revisión del #287): una ya cobrada que se llame como un producto no
    /// toca la autorización del precio de ese producto.
    /// </summary>
    [Fact]
    public async Task Lo_que_manda_la_caja_solo_se_compara_con_las_impresiones_por_cobrar()
    {
        var porCobrar = Trabajo("Tesis.pdf");
        var cobrada = Trabajo("Pluma azul");
        cobrada.Cobro = EstadoCobroImpresion.Cobrada;
        await using (var db = _base.Contexto())
        {
            db.AddRange(porCobrar, cobrada);
            await db.SaveChangesAsync();
        }

        await using (var db = _base.Contexto())
        {
            Assert.Equal("Precio de «Pluma azul»: $12.00 → $10.00",
                await SinNombreDeDocumento.LimpiarAsync(db, _matriz, AccionControlada.CambiarPrecio, "Precio de «Pluma azul»: $12.00 → $10.00"));
            Assert.Equal($"Precio de «Impresión {porCobrar.NumeroDelDia}»: $10.00 → $8.00",
                await SinNombreDeDocumento.LimpiarAsync(db, _matriz, AccionControlada.CambiarPrecio, "Precio de «Tesis.pdf»: $10.00 → $8.00"));
        }
    }
}
