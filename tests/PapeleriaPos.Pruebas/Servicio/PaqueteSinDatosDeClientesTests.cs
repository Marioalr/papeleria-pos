using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Inventario;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El paquete de soporte (<c>juntar-datos-piloto</c>) sale de la tienda para revisarlo fuera: la copia de la base y la bitácora en CSV no
/// llevan los datos de los clientes ni de los proveedores (auditoría 2, A6-16). Cada uno se queda con su Id y sus montos, con un seudónimo
/// («Cliente 1») en lugar del nombre, también donde el POS lo escribió en un texto, y sin teléfono, RFC ni notas.
/// </summary>
public sealed class PaqueteSinDatosDeClientesTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"paquete-sin-clientes-{Guid.NewGuid():N}");

    public PaqueteSinDatosDeClientesTests() => Directory.CreateDirectory(_carpeta);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    // Lo que no debe salir: ningún valor de estos puede quedar en el archivo del paquete.
    private const string Cliente = "NOMBRE-CLIENTE-PRUEBA";
    private const string ClienteLargo = "NOMBRE-CLIENTE-PRUEBA-SEGUNDO";
    private const string Telefono = "0000000071";
    private const string NotaDelCliente = "NOTA-DEL-CLIENTE-PRUEBA";
    private const string Proveedor = "PROVEEDOR-PRUEBA-UNO";
    private const string Rfc = "XAXX010101000";
    private const string NotaDelProveedor = "NOTA-DEL-PROVEEDOR-PRUEBA";
    private const string MotivoDelAjuste = "MOTIVO-AJUSTE-PRUEBA";
    private const string Referencia = "REFERENCIA-TRANSFERENCIA-PRUEBA";
    private const string Factura = "FACTURA-XML-DEL-PROVEEDOR";
    private const string DocumentoDelHistorial = "DOCUMENTO-HISTORIAL-PRUEBA";
    private const string DocumentoCotizado = "DOCUMENTO-COTIZADO-PRUEBA";

    private static readonly string[] Quitados =
        [Cliente, Telefono, NotaDelCliente, Proveedor, Rfc, NotaDelProveedor, MotivoDelAjuste, Referencia, Factura, DocumentoDelHistorial, DocumentoCotizado];

    /// <summary>Un respaldo con dos clientes (uno cuyo nombre empieza como el del otro), un proveedor y lo que el POS escribió de ellos.</summary>
    private async Task<(string Copia, Guid ClienteId, Guid MovimientoId)> RespaldoAsync()
    {
        var copia = Path.Combine(_carpeta, "respaldos", "pos-2026-12-11-ahora-0000.db");
        Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
        await BasePlantilla.CopiarAAsync(copia);
        // Con su Id fijo: el seudónimo va por Id, y dos hechos en el mismo milisegundo salen en cualquier orden.
        var cliente = new ClienteRegistrado
        {
            Id = Guid.Parse("00000000-0000-7000-8000-000000000001"), Nombre = Cliente, Telefono = Telefono, Nota = NotaDelCliente, LimiteCreditoCentavos = 50_000,
        };
        var otro = new ClienteRegistrado { Id = Guid.Parse("00000000-0000-7000-8000-000000000002"), Nombre = ClienteLargo, Telefono = "0000000072" };
        var proveedor = new Proveedor { Nombre = Proveedor, Telefono = "0000000073", Rfc = Rfc, Notas = NotaDelProveedor };
        var movimiento = new MovimientoCredito
        {
            Id = Guid.NewGuid(), ClienteId = cliente.Id, SucursalId = Guid.NewGuid(), UsuarioId = Guid.NewGuid(), Tipo = TipoMovimientoCredito.Ajuste,
            MontoCentavos = 12_300, FechaUtc = DateTime.UtcNow, SaldoCentavos = 12_300, Motivo = MotivoDelAjuste,
        };
        await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={copia};Pooling=False")))
        {
            await db.Database.OpenConnectionAsync();
            // Sin armar la sucursal, la caja ni las compras: aquí solo importa lo que dice de cada quien.
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF;");
            db.AddRange(cliente, otro, proveedor, movimiento);
            db.Add(new Abono { ClienteId = cliente.Id, MontoCentavos = 5_000, Referencia = Referencia, MotivoCancelacion = MotivoDelAjuste, FechaUtc = DateTime.UtcNow });
            db.Add(new AperturaCajon { CajaId = Guid.NewGuid(), Motivo = MotivoApertura.Abono, Nota = $"Abono A-1 de «{Cliente}»", FechaUtc = DateTime.UtcNow });
            db.AddRange(
                new Bitacora { SucursalId = Guid.NewGuid(), Accion = AccionControlada.DarCredito, Detalle = $"Privilegios de «{Cliente}»: crédito $0.00 → $500.00", FechaUtc = DateTime.UtcNow },
                new Bitacora { SucursalId = Guid.NewGuid(), Accion = AccionControlada.AdministrarClientes, Detalle = $"Alta del cliente «{ClienteLargo}»", FechaUtc = DateTime.UtcNow },
                new Bitacora
                {
                    SucursalId = Guid.NewGuid(), Accion = AccionControlada.Descuento, Detalle = $"Descuento: {ClienteRegistrado.MotivoDescuento(Cliente)}", FechaUtc = DateTime.UtcNow,
                },
                new Bitacora { SucursalId = Guid.NewGuid(), Accion = AccionControlada.RecibirMercancia, Detalle = $"Recibió la compra C-1 de «{Proveedor}»: 3 productos", FechaUtc = DateTime.UtcNow });
            db.Add(new CompraDocumento
            {
                CompraId = Guid.NewGuid(), Nombre = "factura.xml", Contenido = Encoding.UTF8.GetBytes($"<cfdi Rfc=\"{Rfc}\">{Factura}</cfdi>"), RfcEmisor = Rfc,
            });
            db.Add(new TrabajoHistorialControlPrint
            {
                SucursalId = Guid.NewGuid(), TrabajoId = 8, DetectadoUtc = DateTime.UtcNow, Documento = DocumentoDelHistorial, Pc = "CAJA-1", Estado = "Impreso", Cobro = "Cobrado",
            });
            db.Add(new CotizacionImpresion
            {
                SucursalId = Guid.NewGuid(), CreadaUtc = DateTime.UtcNow, VenceUtc = DateTime.UtcNow.AddDays(1), Documento = DocumentoCotizado, Tamano = "Carta",
                TipoPapel = "Bond", Calidad = "Normal",
            });
            db.Add(new SolicitudRemota
            {
                Accion = AccionControlada.DarCredito, SucursalId = Guid.NewGuid(), SolicitanteId = Guid.NewGuid(),
                Detalle = $"Privilegios de «{Cliente}»: crédito $0.00 → $500.00", CreadaUtc = DateTime.UtcNow, VenceUtc = DateTime.UtcNow.AddMinutes(10),
            });
            await db.SaveChangesAsync();
        }
        return (copia, cliente.Id, movimiento.Id);
    }

    [Fact]
    public async Task La_copia_del_paquete_no_lleva_los_datos_de_los_clientes_ni_de_los_proveedores()
    {
        var (copia, clienteId, movimientoId) = await RespaldoAsync();
        var paraElZip = Path.Combine(_carpeta, "zip", "base", Path.GetFileName(copia));

        await JuntarDatosDelPiloto.CopiaSinSecretosAsync(copia, paraElZip);

        await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={paraElZip};Pooling=False")))
        {
            // Cada cliente sigue con su Id y su crédito (sirven para el diagnóstico), con su seudónimo y sin teléfono ni nota.
            var clientes = await db.ClientesRegistrados.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
            Assert.Equal(["Cliente 1", "Cliente 2"], clientes.Select(c => c.Nombre));
            Assert.All(clientes, c => Assert.Null(c.Telefono));
            Assert.All(clientes, c => Assert.Null(c.Nota));
            Assert.Equal(50_000, clientes.Single(c => c.Id == clienteId).LimiteCreditoCentavos);
            var proveedor = await db.Proveedores.AsNoTracking().SingleAsync();
            Assert.Equal(("Proveedor 1", (string?)null, (string?)null, (string?)null), (proveedor.Nombre, proveedor.Telefono, proveedor.Rfc, proveedor.Notas));
            var movimiento = await db.MovimientosCredito.AsNoTracking().SingleAsync(m => m.Id == movimientoId);
            Assert.Equal((12_300L, "(quitado)"), (movimiento.MontoCentavos, movimiento.Motivo));
            Assert.Equal("(quitado)", (await db.Abonos.AsNoTracking().SingleAsync()).Referencia);
            // Donde el POS los nombró, con el seudónimo.
            var nombre = (await db.ClientesRegistrados.AsNoTracking().SingleAsync(c => c.Id == clienteId)).Nombre;
            var detalles = await db.Bitacora.AsNoTracking().Select(b => b.Detalle).ToListAsync();
            Assert.Contains($"Privilegios de «{nombre}»: crédito $0.00 → $500.00", detalles);
            Assert.Contains($"Descuento: {ClienteRegistrado.MotivoDescuento(nombre)}", detalles);
            Assert.Contains("Recibió la compra C-1 de «Proveedor 1»: 3 productos", detalles);
            Assert.Equal($"Abono A-1 de «{nombre}»", (await db.AperturasCajon.AsNoTracking().SingleAsync()).Nota);
            Assert.Equal($"Privilegios de «{nombre}»: crédito $0.00 → $500.00", (await db.SolicitudesRemotas.AsNoTracking().SingleAsync()).Detalle);
            var documento = await db.ComprasDocumentos.AsNoTracking().SingleAsync();
            Assert.Equal(("(quitado)", 0, (string?)null), (documento.Nombre, documento.Contenido.Length, documento.RfcEmisor));
        }
        // Ni en una página libre del archivo.
        var archivo = File.ReadAllBytes(paraElZip).AsSpan();
        foreach (var quitado in Quitados)
            Assert.True(archivo.IndexOf(Encoding.UTF8.GetBytes(quitado)) < 0, $"«{quitado}» sigue en la copia del paquete.");

        // El respaldo del que sale, como estaba.
        await using (var db = new PosDbContext(BaseDeDatos.Opciones($"Data Source={copia};Pooling=False")))
            Assert.Equal(Telefono, (await db.ClientesRegistrados.AsNoTracking().SingleAsync(c => c.Id == clienteId)).Telefono);
    }

    [Fact]
    public async Task La_bitacora_del_paquete_dice_los_mismos_seudonimos_que_la_copia()
    {
        var (copia, _, _) = await RespaldoAsync();
        var salida = Path.Combine(_carpeta, "csv");
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(DateTime.UtcNow));

        await JuntarDatosDelPiloto.ExportarAsync(copia, hoy.AddDays(-1), hoy.AddDays(1), salida);

        var bitacora = File.ReadAllText(Path.Combine(salida, "bitacora.csv"), Encoding.UTF8);
        Assert.DoesNotContain(Cliente, bitacora);
        Assert.DoesNotContain(Proveedor, bitacora);
        Assert.Contains("Privilegios de «Cliente 1»", bitacora);
        // El de nombre más largo no se cambia a medias.
        Assert.Contains("Alta del cliente «Cliente 2»", bitacora);
        Assert.Contains(ClienteRegistrado.MotivoDescuento("Cliente 1"), bitacora);
        Assert.Contains("de «Proveedor 1»", bitacora);
    }
}
