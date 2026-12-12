using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Servicio;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El nombre del documento de un cliente (el que le puso él, o la página oficial con su CURP) se cambia por uno neutro a los 7 días de
/// cobrado o de no vendido, como la miniatura (auditoría 2, A6-15). Lo que parecía un servicio se queda con un nombre que se sigue reconociendo
/// como ese servicio (el reporte los cuenta); lo de un trámite del POS ya es neutro y no se toca.
/// </summary>
public sealed class NombresDeDocumentosViejosTests : IDisposable
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"nombres-viejos-{Guid.NewGuid():N}");

    public NombresDeDocumentosViejosTests() => Directory.CreateDirectory(_carpeta);

    private string Cadena => $"Data Source={Path.Combine(_carpeta, "pos.db")};Pooling=False";

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_carpeta))
            Directory.Delete(_carpeta, recursive: true);
    }

    [Fact]
    public void Cada_servicio_se_sigue_reconociendo_con_su_nombre_neutro()
    {
        foreach (var servicio in ServiciosReconocidos.Todos)
        {
            var neutro = TrabajoImpresion.NombreDeServicio(servicio);
            Assert.NotEqual(TrabajoImpresion.NombreQuitado, neutro);
            Assert.Equal(servicio, ServiciosReconocidos.De(neutro, 1));
            // Ya neutro, se queda igual.
            Assert.Equal(neutro, TrabajoImpresion.NombreNeutro(neutro, 1));
            Assert.Contains(neutro, TrabajoImpresion.NombresNeutros);
        }
        Assert.Equal("CURP", TrabajoImpresion.NombreNeutro("CURP_ABCD000000HDFXXX00.pdf", 1));
        Assert.Equal(TrabajoImpresion.NombreQuitado, TrabajoImpresion.NombreNeutro("Microsoft Word - Tarea de historia.docx", 4));
        // Con muchas caras no era servicio, aunque se llamara así: tampoco lo es con el neutro.
        Assert.Equal(TrabajoImpresion.NombreQuitado, TrabajoImpresion.NombreNeutro("curp.pdf", 40));
        Assert.Null(ServiciosReconocidos.De(TrabajoImpresion.NombreQuitado, 1));
        Assert.Equal(TrabajoImpresion.NombreQuitado, TrabajoImpresion.NombreNeutro(TrabajoImpresion.NombreQuitado, 1));
        // Lo de un trámite del POS ya es del POS: se queda.
        Assert.Equal("T-0042 · CURP", TrabajoImpresion.NombreNeutro("T-0042 · CURP", 1));
    }

    private static TrabajoImpresion Trabajo(string documento, EstadoCobroImpresion cobro, int? diasCobrada, TipoTrabajoImpresion tipo = TipoTrabajoImpresion.Impresion) => new()
    {
        SucursalId = Guid.NewGuid(), CajaId = Guid.NewGuid(), Tipo = tipo, Pc = "CAJA-1", Cola = "Cola", Documento = documento, Tamano = "Carta",
        TipoPapel = "Bond", Calidad = "Normal", DetalleJson = "[]", Caras = 1, ImpresoUtc = DateTime.UtcNow.AddDays(-(diasCobrada ?? 30) - 1), Cobro = cobro,
        CobroUtc = diasCobrada is { } dias ? DateTime.UtcNow.AddDays(-dias) : null,
    };

    [Fact]
    public async Task A_los_siete_dias_de_cobrado_el_nombre_del_documento_se_cambia_por_uno_neutro()
    {
        await BasePlantilla.CopiarAAsync(Path.Combine(_carpeta, "pos.db"));
        var hoy = DateTime.UtcNow;
        Dictionary<string, Guid> ids;
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            await db.Database.OpenConnectionAsync();
            // Sin armar la sucursal ni la venta: aquí solo importa el nombre.
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF;");
            var trabajos = new Dictionary<string, TrabajoImpresion>
            {
                ["curp"] = Trabajo("CURP_ABCD000000HDFXXX00.pdf", EstadoCobroImpresion.Cobrada, 8),
                ["no-vendida"] = Trabajo("WhatsApp Image de un cliente.jpeg", EstadoCobroImpresion.NoVendida, 9),
                ["reciente"] = Trabajo("Tarea reciente.pdf", EstadoCobroImpresion.Cobrada, 3),
                ["por-cobrar"] = Trabajo("Lo que nadie cobró.pdf", EstadoCobroImpresion.PorCobrar, null),
                ["copias"] = Trabajo("Copias del panel", EstadoCobroImpresion.Cobrada, 8, TipoTrabajoImpresion.Copia),
                ["tramite"] = Trabajo("T-0042 · CURP", EstadoCobroImpresion.EnTramite, 8),
            };
            db.AddRange(trabajos.Values);
            db.Add(new TrabajoControlPrintCobrado
            {
                SucursalId = Guid.NewGuid(), TrabajoId = 7, DetectadoUtc = hoy.AddDays(-20), VentaId = Guid.NewGuid(), Documento = "Recibo CFE de un cliente.pdf",
                Pc = "CAJA-1", CobradoUtc = hoy.AddDays(-20),
            });
            db.Add(new TrabajoHistorialControlPrint
            {
                SucursalId = Guid.NewGuid(), TrabajoId = 8, DetectadoUtc = hoy.AddDays(-60), Documento = "acta de nacimiento de alguien.pdf", Pc = "CAJA-1",
                Estado = "Impreso", Cobro = "Cobrado", Caras = 1,
            });
            var vencida = new CotizacionImpresion
            {
                SucursalId = Guid.NewGuid(), CreadaUtc = hoy.AddDays(-30), VenceUtc = hoy.AddDays(-15), Documento = "Tesis de un cliente.pdf",
                Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal",
            };
            var vigente = new CotizacionImpresion
            {
                SucursalId = Guid.NewGuid(), CreadaUtc = hoy, VenceUtc = hoy.AddDays(CotizacionImpresion.DiasQueVale), Documento = "Por imprimir.pdf",
                Tamano = "Carta", TipoPapel = "Bond", Calidad = "Normal",
            };
            db.AddRange(vencida, vigente);
            await db.SaveChangesAsync();
            ids = trabajos.ToDictionary(t => t.Key, t => t.Value.Id);
            ids["vencida"] = vencida.Id;
            ids["vigente"] = vigente.Id;
        }

        // La vuelta de cada hora del servicio: lo de los clientes, una vez al día, antes de la copia del día.
        new ServicioRespaldos(Cadena, Path.Combine(_carpeta, "respaldos"), 30, NullLogger<ServicioRespaldos>.Instance).DiarioSiFalta();

        await using (var db = new PosDbContext(BaseDeDatos.Opciones(Cadena)))
        {
            async Task<string> Documento(string cual) => (await db.Set<TrabajoImpresion>().AsNoTracking().SingleAsync(t => t.Id == ids[cual])).Documento;
            Assert.Equal("CURP", await Documento("curp"));
            Assert.Equal(TrabajoImpresion.NombreQuitado, await Documento("no-vendida"));
            Assert.Equal("Tarea reciente.pdf", await Documento("reciente"));
            Assert.Equal("Lo que nadie cobró.pdf", await Documento("por-cobrar"));
            Assert.Equal("Copias del panel", await Documento("copias"));
            Assert.Equal("T-0042 · CURP", await Documento("tramite"));
            Assert.Equal("Recibo CFE", (await db.Set<TrabajoControlPrintCobrado>().AsNoTracking().SingleAsync()).Documento);
            Assert.Equal("Acta de nacimiento", (await db.Set<TrabajoHistorialControlPrint>().AsNoTracking().SingleAsync()).Documento);
            Assert.Equal(TrabajoImpresion.NombreQuitado, (await db.Set<CotizacionImpresion>().AsNoTracking().SingleAsync(c => c.Id == ids["vencida"])).Documento);
            Assert.Equal("Por imprimir.pdf", (await db.Set<CotizacionImpresion>().AsNoTracking().SingleAsync(c => c.Id == ids["vigente"])).Documento);

            // Lo que ya es neutro no se vuelve a cambiar.
            Assert.Equal(0, ImpresionesDelPos.QuitarNombresViejos(db, hoy.AddDays(-7)));
        }
        // Y el nombre de antes no se queda en el archivo (lo borrado queda en ceros, A6-14).
        await using (var conexion = new SqliteConnection(Cadena))
        {
            await conexion.OpenAsync();
            await using var comando = conexion.CreateCommand();
            comando.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await comando.ExecuteNonQueryAsync();
        }
        var archivo = File.ReadAllBytes(Path.Combine(_carpeta, "pos.db")).AsSpan();
        Assert.Equal(-1, archivo.IndexOf("CURP_ABCD"u8));
        Assert.Equal(-1, archivo.IndexOf("WhatsApp Image de un cliente"u8));
        Assert.Equal(-1, archivo.IndexOf("Tesis de un cliente"u8));
    }
}
