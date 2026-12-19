using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Datos.Importacion;
using PapeleriaPos.Herramientas;
using PapeleriaPos.Herramientas.Ficticios;
using PapeleriaPos.Herramientas.Simulador;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Pruebas.Datos;
using PapeleriaPos.Pruebas.Servicio;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Herramientas;

/// <summary>
/// Paso 7 (docs/prueba-sucursales-linux.md y docs/propuestas/central-subida-y-cuadre.md): el central levantado con dos sucursales
/// simuladas, fallas provocadas de red y de subida al central, verificación del cuadre de ambas sucursales y detección explícita de
/// una diferencia sembrada en la réplica.
/// </summary>
public sealed class SimuladorCentralTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-simulador-central-{Guid.NewGuid():N}");
    private string CarpetaCentral => Path.Combine(_carpeta, "central");
    private FabricaDePrueba _central = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(CarpetaCentral);
        _central = new FabricaDePrueba(b =>
        {
            b.UseSetting(ModoCentral.Clave, "Central");
            b.UseSetting("Datos:Carpeta", CarpetaCentral);
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<ReplicasDelCentral>();
                s.AddSingleton(new ReplicasDelCentral(CarpetaCentral, migrarNueva: CentralDePrueba.CopiarPlantillaAsync));
            });
        });
        _ = _central.Server;
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _central.DisposeAsync();
        SqliteConnection.ClearAllPools();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    private sealed class CanalConFallas(Func<HttpMessageHandler> destino, Func<bool> cortado, Action contarFalla) : CanalAlCentral
    {
        public override HttpClient Cliente(Uri direccion) =>
            new(new Manejador(destino(), cortado, contarFalla), disposeHandler: true) { BaseAddress = direccion };

        private sealed class Manejador(HttpMessageHandler interno, Func<bool> cortado, Action contarFalla) : DelegatingHandler(interno)
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (cortado())
                {
                    contarFalla();
                    throw new HttpRequestException("Falla de red hacia el central provocada por la prueba.");
                }
                return base.SendAsync(request, cancellationToken);
            }
        }
    }

    private async Task<(string Ruta, FabricaDePrueba Fabrica)> ArrancarSucursalAsync(
        string subcarpeta, int semilla, string nombreSucursal, string claveSucursal, Func<bool> cortado, Action contarFalla)
    {
        var carpeta = Path.Combine(_carpeta, subcarpeta);
        Directory.CreateDirectory(carpeta);
        var ruta = Path.Combine(carpeta, "pos.db");
        await BasePlantilla.CopiarAAsync(ruta);
        await using (var db = new PosDbContext(BaseDeDatos.Opciones(ArchivosDePrueba.Cadena(ruta))))
        {
            await BaseDeDatos.PrepararAsync(db);
            await GuardadoLote.GuardarAsync(GeneradorFicticios.Generar(new OpcionesFicticios { Semilla = semilla, Dias = 30 }), db);
            var suc = await db.Sucursales.SingleAsync();
            suc.Nombre = nombreSucursal;
            suc.Clave = claveSucursal;
            await db.SaveChangesAsync();
            await PapeleriaFicticiaReciente.RecorrerAsync(db);
            await PreparacionCaja.PrepararAsync(db);
        }
        var fabrica = new FabricaDePrueba(b =>
        {
            b.UseSetting("ConnectionStrings:Pos", $"Data Source={ruta};Pooling=False");
            b.UseSetting("Respaldos:Activo", "false");
            b.UseSetting("Telegram:Activo", "false");
            b.UseSetting(EnlaceConElCentral.ClaveActivo, "true");
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<CanalAlCentral>();
                s.AddSingleton<CanalAlCentral>(new CanalConFallas(() => _central.Server.CreateHandler(), cortado, contarFalla));
            });
        });
        _ = fabrica.Server;
        return (ruta, fabrica);
    }

    [Fact]
    public async Task Dos_sucursales_con_el_central_fallas_de_red_y_diferencia_sembrada()
    {
        var cortado = false;
        var fallas = 0;
        var (ruta1, s1) = await ArrancarSucursalAsync("s1", 2026, "Sucursal Centro", "S1", () => cortado, () => Interlocked.Increment(ref fallas));
        var (ruta2, s2) = await ArrancarSucursalAsync("s2", 2027, "Sucursal Norte", "S2", () => cortado, () => Interlocked.Increment(ref fallas));
        try
        {
            var opcionesCajas = new OpcionesSimulador
            {
                Cajas = 2,
                Tickets = 8,
                Minutos = 0,
                Semilla = 11,
                Caida = new CaidaDeRed(0.4, Tickets: 2),
                Espera = TimeSpan.FromSeconds(90),
            };

            var resultado = await SimuladorCentral.ProbarSucursalesAsync(
                [
                    new("Sucursal Centro", ruta1, Path.Combine(_carpeta, "s1"), new Uri("http://localhost/"),
                        () => new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta1};Pooling=False")), _ => s1.Server.CreateHandler()),
                    new("Sucursal Norte", ruta2, Path.Combine(_carpeta, "s2"), new Uri("http://localhost/"),
                        () => new PosDbContext(BaseDeDatos.Opciones($"Data Source={ruta2};Pooling=False")), _ => s2.Server.CreateHandler()),
                ],
                new Uri("http://127.0.0.1:5090/"),
                CarpetaCentral,
                () => _central.CreateClient(),
                () => Volatile.Write(ref cortado, true),
                () => Volatile.Write(ref cortado, false),
                () => Volatile.Read(ref fallas),
                opcionesCajas,
                sembrarDiferencia: true,
                TextWriter.Null);

            var informe = SimuladorCentral.InformeMarkdown(resultado);
            Assert.True(resultado.Paso, informe);
            Assert.True(resultado.Cuadra, informe);
            Assert.Equal(2, resultado.Sucursales.Count);
            Assert.NotEqual(resultado.Sucursales[0].SucursalId, resultado.Sucursales[1].SucursalId);
            Assert.All(resultado.Cuadre, r => Assert.True(r.Bien, $"{r.Que}: {string.Join(" / ", r.Detalles)}"));
            Assert.All(resultado.Sucursales, s =>
            {
                Assert.Equal(ResultadoDelCuadre.Cuadra, s.RespuestaDelCuadre?.Resultado);
                Assert.NotNull(s.EstadoDelCentral?.ComparadoUtc);
                Assert.False(s.EstadoDelCentral!.ConDiferencia);
                Assert.False(s.EstadoDelCentral.ConDiaDistinto);
                Assert.Empty(s.DiferenciasConReplica);
            });
            // Hubo fallas provocadas al central mientras vendían y además una caja tuvo caída local: todo subió y cuadró.
            Assert.True(resultado.FallasProvocadas > 0, $"No hubo fallas provocadas hacia el central.\n{informe}");
            Assert.All(resultado.Sucursales, s => Assert.NotNull(s.SimulacionCajas.Cajas[1].Caida?.Fin));

            // Escenario negativo explícito: diferencia sembrada en la réplica detectada por el central y por Cuadre.RevisarCentral.
            Assert.NotNull(resultado.DiferenciaSembrada);
            Assert.True(resultado.DiferenciaSembrada!.DetectadaPorElCentral, informe);
            Assert.True(resultado.DiferenciaSembrada.DetectadaPorElCuadre, informe);
            Assert.Contains(resultado.DiferenciaSembrada.Diferencias, d => d.Contains("Ventas", StringComparison.Ordinal));
        }
        finally
        {
            await s1.DisposeAsync();
            await s2.DisposeAsync();
        }
    }

    [Fact]
    public void RevisarCentral_detecta_diferencia_sembrada_pendientes_y_una_sola_sucursal()
    {
        var una = Guid.NewGuid();
        var otra = Guid.NewGuid();
        var revs = Cuadre.RevisarCentral([
            new Cuadre.SucursalEnElCentral(una, "Sucursal 1", 3,
                new EstadoDelCuadre(una, "Sucursal 1", DateTime.UtcNow, "distinto", DateTime.UtcNow, ConDiferencia: true, SinCuadrar: false),
                ["Ventas: en tienda 10 ($500.00), en réplica 10 ($505.00)."],
                RespuestaDelCuadre: new RespuestaDelCuadre(ResultadoDelCuadre.Distinto, Guid.NewGuid(), 10, DateTime.UtcNow, ["Ventas"], [], [], [])),
        ]);

        Assert.Contains(revs, r => !r.Bien && r.Que.Contains("dos sucursales distintas"));
        Assert.Contains(revs, r => !r.Bien && r.Que.Contains("sin pendientes") && r.Detalles.Any(d => d.Contains("3 cambios pendientes")));
        Assert.Contains(revs, r => !r.Bien && r.Que.Contains("réplica igual a la tienda") && r.Detalles.Any(d => d.Contains("Ventas")));
        Assert.Contains(revs, r => !r.Bien && r.Que.Contains("cuadre del central") && r.Detalles.Any(d => d.Contains("Distinto")));

        var limpias = Cuadre.RevisarCentral([
            new Cuadre.SucursalEnElCentral(una, "Sucursal 1", 0,
                new EstadoDelCuadre(una, "Sucursal 1", DateTime.UtcNow, "cuadra", DateTime.UtcNow, ConDiferencia: false, SinCuadrar: false),
                []),
            new Cuadre.SucursalEnElCentral(otra, "Sucursal 2", 0,
                new EstadoDelCuadre(otra, "Sucursal 2", DateTime.UtcNow, "cuadra", DateTime.UtcNow, ConDiferencia: false, SinCuadrar: false),
                []),
        ]);
        Assert.All(limpias, r => Assert.True(r.Bien, string.Join(" | ", r.Detalles)));
    }
}
