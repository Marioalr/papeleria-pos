using System.Data.Common;
using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Ventas;
using Xunit.Abstractions;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El estado de la bandeja del puente se lee de un mismo momento de la base (auditoría 2, A11-59). <see cref="PapeleriaPos.Servicio.EnvioVentasEleventa.EstadoAsync"/>
/// arma las listas (por revisar, pendientes, folios repetidos), sus cuentas y lo relacionado en varias consultas. Sin una foto, un envío que
/// cambiaba de estado entre la lista de por revisar y la de pendientes no salía en ninguna, o salía en las dos, y las cuentas, leídas al final,
/// no cuadraban con la lista: así fallaban al azar las pruebas que esperan a la bandeja.
/// <para>
/// Aquí el cambio se fuerza sin tiempos: un interceptor de EF, en cuanto se termina de leer la lista de por revisar, cambia el envío con otra
/// conexión. Con la base en WAL esa escritura no espera a la lectura, que sigue abierta; se anota cuánto tardó. Sin eleventa: la bandeja no
/// corre y nadie más mueve el envío.
/// </para>
/// </summary>
public sealed class EstadoDeLaBandejaEnUnaFotoTests(ITestOutputHelper salida)
{
    /// <summary>Si la escritura de la otra conexión tuviera que esperar a la lectura, se rinde en este tiempo en vez de colgar la prueba.</summary>
    private static readonly TimeSpan EsperaDeLaEscritura = TimeSpan.FromSeconds(5);

    [Theory]
    [InlineData(EstadoEnvioEleventa.Pendiente, EstadoEnvioEleventa.PorRevisar)]
    [InlineData(EstadoEnvioEleventa.PorRevisar, EstadoEnvioEleventa.Pendiente)]
    public async Task Un_envio_que_cambia_mientras_se_lee_la_bandeja_sale_una_sola_vez_y_las_cuentas_cuadran_con_la_lista(
        EstadoEnvioEleventa antes, EstadoEnvioEleventa despues)
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (envios, _, envio) = await UnaVentaEnLaBandejaAsync(servicio, antes);

        var cambio = new CambioALaMitad(servicio, envio, despues);
        EstadoEnviosEleventaDto estado;
        await using (var db = ConElCambio(servicio, cambio))
            estado = await envios.EstadoAsync(db);

        // Una foto: la de antes del cambio, el envío una vez y las cuentas como la lista.
        var veces = estado.PorAtender.Count(e => e.Id == envio);
        Assert.True(veces == 1, $"El envío salió {veces} veces en la lista de la bandeja; las cuentas decían {estado.Pendientes} pendientes y "
            + $"{estado.PorRevisar} por revisar.");
        Assert.Equal(antes, estado.PorAtender.Single(e => e.Id == envio).Estado);
        Assert.Equal((estado.PorAtender.Count(e => e.Estado == EstadoEnvioEleventa.Pendiente), estado.PorAtender.Count(e => e.Estado == EstadoEnvioEleventa.PorRevisar)),
            (estado.Pendientes, estado.PorRevisar));
        // Y el cambio sí pasó a la mitad, con la lectura abierta y sin esperarla.
        cambio.Revisar(salida);
        await using (var db = servicio.Base())
            Assert.Equal(despues, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio)).Estado);
    }

    /// <summary>
    /// Quien busca el envío en el estado para anotarlo en la bitácora (anotarlo a mano) lo encuentra aunque la bandeja lo cambie mientras tanto, y
    /// guarda después con el mismo contexto: la lectura ya quitó su transacción y cerró la conexión.
    /// </summary>
    [Fact]
    public async Task Al_anotarlo_a_mano_mientras_la_bandeja_lo_deja_por_revisar_la_bitacora_dice_cual_venta_y_su_importe()
    {
        await using var servicio = await ServicioDePrueba.CrearAsync();
        var (envios, c, envio) = await UnaVentaEnLaBandejaAsync(servicio, EstadoEnvioEleventa.Pendiente);
        EnvioEleventaDto comoSeVe;
        await using (var db = servicio.Base())
            comoSeVe = (await envios.EstadoAsync(db)).PorAtender.Single(e => e.Id == envio);
        Assert.StartsWith("Venta ", comoSeVe.Descripcion);
        Assert.NotEqual(0, comoSeVe.TotalCentavos);
        var dueno = await Leer<SesionDto>(await c.Http.PostAsJsonAsync("api/sesion", new SolicitudEntrada("dueno", "3333")));

        var cambio = new CambioALaMitad(servicio, envio, EstadoEnvioEleventa.PorRevisar);
        await using (var db = ConElCambio(servicio, cambio))
            Assert.True(await envios.AnotarAManoAsync(db, envio, new SolicitudAnotadoAMano(dueno.UsuarioId, null)));

        await using (var db = servicio.Base())
        {
            var anotado = await db.Bitacora.AsNoTracking().SingleAsync(b => b.Detalle.StartsWith("Anotó a mano en eleventa"));
            Assert.Equal(($"Anotó a mano en eleventa: {comoSeVe.Descripcion}", (long?)comoSeVe.TotalCentavos), (anotado.Detalle, anotado.MontoCentavos));
            // Se guardó después de leer el estado, con el mismo contexto.
            Assert.Equal(EstadoEnvioEleventa.AMano, (await db.EnviosAEleventa.AsNoTracking().SingleAsync(e => e.Id == envio)).Estado);
        }
        cambio.Revisar(salida);
    }

    /// <summary>Una venta cobrada en la caja, puesta a mano en la bandeja con ese estado (sin eleventa, el cobro no la pone).</summary>
    private static async Task<(PapeleriaPos.Servicio.EnvioVentasEleventa Envios, PilotoDePrueba.Caja Caja, Guid Envio)> UnaVentaEnLaBandejaAsync(
        ServicioDePrueba servicio, EstadoEnvioEleventa estado)
    {
        var c = await AbrirAsync(servicio, await MapearAsync(servicio));
        var venta = (await CobrarAsync(c, plumas: 2)).VentaId!.Value;
        await using var db = servicio.Base();
        Assert.False(await db.EnviosAEleventa.AnyAsync(), "Sin eleventa, la bandeja tenía que estar vacía.");
        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Venta, VentaId = venta, Estado = estado, CreadoUtc = DateTime.UtcNow };
        db.EnviosAEleventa.Add(envio);
        await db.SaveChangesAsync();
        return (servicio.Fabrica.Services.GetRequiredService<PapeleriaPos.Servicio.EnvioVentasEleventa>(), c, envio.Id);
    }

    private static PosDbContext ConElCambio(ServicioDePrueba servicio, CambioALaMitad cambio) =>
        new(new DbContextOptionsBuilder<PosDbContext>().UseSqlite($"Data Source={servicio.Ruta};Pooling=False").AddInterceptors(cambio).Options);

    /// <summary>
    /// En cuanto se termina de leer la lista de por revisar de la bandeja (la primera consulta del estado), cambia el envío con otra conexión, una
    /// sola vez. Anota si iba dentro de la transacción de la lectura y cuánto tardó la escritura; un error se guarda y lo dice <see cref="Revisar"/>.
    /// </summary>
    private sealed class CambioALaMitad(ServicioDePrueba servicio, Guid envio, EstadoEnvioEleventa nuevo) : DbCommandInterceptor
    {
        private string? _consulta;
        private bool _conLaLecturaAbierta;
        private TimeSpan _tardo;
        private int _filas;
        private Exception? _error;

        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            if (_consulta is null && command.CommandText.Contains("\"EnviosAEleventa\"", StringComparison.Ordinal)
                && command.CommandText.Contains("ORDER BY", StringComparison.Ordinal) && command.CommandText.Contains("'PorRevisar'", StringComparison.Ordinal))
            {
                _consulta = command.CommandText;
                _conLaLecturaAbierta = command.Transaction is not null && eventData.Context?.Database.CurrentTransaction is not null;
                var reloj = Stopwatch.StartNew();
                try
                {
                    using var otra = servicio.Base();
                    otra.Database.SetCommandTimeout(EsperaDeLaEscritura);
                    _filas = otra.EnviosAEleventa.Where(e => e.Id == envio).ExecuteUpdate(s => s.SetProperty(e => e.Estado, nuevo));
                }
                catch (Exception ex)
                {
                    _error = ex;
                }
                _tardo = reloj.Elapsed;
            }
            return result;
        }

        /// <summary>Que el cambio se hizo, una vez, a la mitad de la lectura del estado y sin esperarla.</summary>
        public void Revisar(ITestOutputHelper salida)
        {
            Assert.True(_consulta is not null, "El cambio nunca se hizo: ninguna consulta de la lista de por revisar de la bandeja pasó por el interceptor.");
            salida.WriteLine($"Escritura de la otra conexión a {nuevo}, con la lectura del estado abierta: {_tardo.TotalMilliseconds:0.0} ms.");
            Assert.True(_error is null, $"La escritura de la otra conexión falló tras {_tardo.TotalMilliseconds:0} ms: {_error}");
            Assert.Equal(1, _filas);
            Assert.True(_conLaLecturaAbierta, $"La lista de por revisar no se leyó dentro de la transacción de lectura del estado:\n{_consulta}");
            Assert.True(_tardo < EsperaDeLaEscritura, $"La escritura de la otra conexión esperó {_tardo.TotalMilliseconds:0} ms a la lectura.");
        }
    }
}
