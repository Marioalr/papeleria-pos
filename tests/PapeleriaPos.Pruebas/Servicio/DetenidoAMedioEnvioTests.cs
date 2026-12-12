using System.Globalization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Pruebas.Eleventa;
using static PapeleriaPos.Pruebas.Servicio.PilotoDePrueba;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// El servicio se detiene mientras la bandeja escribe una venta en eleventa (en <c>EnvioVentasEleventa</c>, el catch «se detuvo el
/// servicio a medio envío»). La escritura va sin cancelación (<c>FirebirdSinCancelar</c>): al detenerse, la bandeja deja de esperarla,
/// da el intento por perdido y la escritura sigue sola. Son dos pruebas porque cuidan dos cosas distintas:
/// <list type="bullet">
/// <item>Si el paro llega antes de confirmar, lo que confirma tarde se deshace: justo antes del commit, la escritura pregunta si
/// todavía la esperan (<c>CajaEnEleventa.SigueEsperando</c>), y el intento perdido dice que no.</item>
/// <item>Si llega después (eleventa ya confirmó, o el paro cayó entre esa pregunta y el commit, una ventana que la pregunta no puede
/// cerrar), ya no hay nada que deshacer. Ahí lo único que evita un segundo ticket es la red de abajo: al volver, la venta se busca
/// en eleventa por su marca antes de escribirla. Esa es la segunda prueba, y no es una variante de la primera.</item>
/// </list>
/// <para>
/// El momento lo da un intermediario delante de Firebird (<see cref="ProxyFirebird"/>) que retiene lo que contesta a la escritura,
/// sin cortarla, en cuanto pasa un texto: la prueba espera a que lo retenga y entonces detiene el servicio. Sin tiempos fijos, y
/// cada espera con su tope y su mensaje. Si nadie diera el intento por perdido, al soltarla la escritura se confirmaría.
/// </para>
/// <para>
/// La primera vida del servicio es un anfitrión aparte (<c>WithWebHostBuilder</c>) que la prueba misma detiene y desecha a media
/// escritura: no se queda para el final de la prueba, donde se esperaría el candado de su bandeja, que tiene tomado la escritura
/// retenida. La segunda vida es el anfitrión de siempre, directo a eleventa; su primera vuelta manda lo pendiente y la prueba no le
/// pide otra, así que al terminar no queda nada a medias con eleventa.
/// </para>
/// </summary>
public sealed class DetenidoAMedioEnvioTests
{
    /// <summary>Lo que anota el catch al detenerse el servicio a medio envío (aquí, en la vuelta de la bandeja; el cobro no manda).</summary>
    private const string SeDetuvo = "se detuvo el servicio a medio envío: al volver se busca en eleventa por su marca";

    /// <summary>Lo más que espera cada condición: con todas las pruebas a la vez, el Firebird de prueba tarda.</summary>
    private static readonly TimeSpan Tope = TimeSpan.FromMinutes(1);

    [FactConFirebird]
    public async Task Si_se_detiene_antes_de_que_eleventa_confirme_lo_que_confirma_tarde_se_deshace_y_al_volver_entra_una_vez()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(AjustesDeLaPrueba(e));
        var antes = await ComoEstaAsync(e);
        var registro = new RegistroEnMemoria();
        var proxy = new ProxyFirebird(e.Servidor.Servidor, e.Servidor.Puerto) { SoloProtocolo10 = true, Retener = true };
        var primera = PrimeraVida(servicio, proxy, registro);
        try
        {
            // Ya insertó el ticket y va en sus artículos: falta el commit.
            var (venta, marca) = await CobrarYRetenerAsync(servicio, primera, proxy, "INSERT INTO VENTATICKETS_ARTICULOS");

            // 1. A media escritura: su transacción está abierta y no hay nada confirmado. Se detiene el servicio, y la escritura
            // sigue abierta después.
            Assert.True(await TransaccionesAsync(e) >= 1, "La escritura retenida no tiene una transacción abierta.");
            Assert.Equal(0, await ConLaMarcaAsync(e, marca));
            await primera.DisposeAsync();
            Assert.True(await TransaccionesAsync(e) >= 1, "La escritura ya no estaba abierta cuando terminó de detenerse el servicio.");

            // 2. El intento quedó perdido: lo dice el registro, y aquí nada guardó su resultado.
            var linea = await registro.EsperarAsync(l => l.Texto.Contains(SeDetuvo), "la línea de «se detuvo el servicio a medio envío»");
            Assert.Contains(" · intento 1 en la vuelta · ", linea.Texto);
            var perdido = await EnvioAsync(servicio, venta);
            Assert.Equal((EstadoEnvioEleventa.Pendiente, 1, (string?)null, (int?)null), (perdido.Estado, perdido.Intentos, perdido.Error, perdido.TicketEleventa));

            // 3. Eleventa contesta tarde y la escritura sigue: como el intento ya se dio por perdido, no confirma, se deshace. No queda
            // ningún renglón con su marca (ni abierto ni cerrado), y la existencia y el turno de eleventa siguen como antes.
            proxy.Soltar();
            await QuietaAsync(e);
            Assert.Equal(0, await ConLaMarcaAsync(e, marca));
            Assert.Equal(antes, await ComoEstaAsync(e));

            // 4. Al volver: la busca por su marca, no está, y entra una sola vez.
            var enviada = await SegundaVidaAsync(servicio, venta);
            Assert.Equal((EstadoEnvioEleventa.Enviada, 2), (enviada.Estado, enviada.Intentos));
            Assert.Equal(1, await ConLaMarcaAsync(e, marca));
            Assert.Equal(enviada.TicketEleventa, await TicketConLaMarcaAsync(e, marca));
            var despues = await ComoEstaAsync(e);
            Assert.Equal((antes.Existencia - 2, antes.Tickets + 1, antes.Ventas + 1), (despues.Existencia, despues.Tickets, despues.Ventas));
        }
        finally
        {
            await SoltarAsync(proxy, primera);
        }
    }

    [FactConFirebird]
    public async Task Si_se_detiene_despues_de_que_eleventa_confirmo_al_volver_la_encuentra_por_su_marca_y_no_la_escribe_otra_vez()
    {
        var (e, _) = await EleventaAsync();
        await using var eleventa = e;
        await using var servicio = await ServicioDePrueba.CrearAsync(AjustesDeLaPrueba(e));
        var antes = await ComoEstaAsync(e);
        var registro = new RegistroEnMemoria();
        var proxy = new ProxyFirebird(e.Servidor.Servidor, e.Servidor.Puerto) { SoloProtocolo10 = true, Retener = true };
        var primera = PrimeraVida(servicio, proxy, registro);
        try
        {
            // Ya confirmó y va en la revisión de su folio (si otra caja tomó el mismo), antes de que aquí se sepa cómo quedó.
            var (venta, marca) = await CobrarYRetenerAsync(servicio, primera, proxy, "AND ID <>");

            // 1. El ticket ya está confirmado en eleventa; la revisión de su folio va a medias. Se detiene el servicio.
            Assert.Equal(1, await ConLaMarcaAsync(e, marca));
            var ticket = await TicketConLaMarcaAsync(e, marca);
            Assert.True(await TransaccionesAsync(e) >= 1, "La revisión retenida no tiene una transacción abierta.");
            await primera.DisposeAsync();

            // 2. El intento quedó perdido: aquí nada guardó que entró.
            var linea = await registro.EsperarAsync(l => l.Texto.Contains(SeDetuvo), "la línea de «se detuvo el servicio a medio envío»");
            Assert.Contains(" · intento 1 en la vuelta · ", linea.Texto);
            var perdido = await EnvioAsync(servicio, venta);
            Assert.Equal((EstadoEnvioEleventa.Pendiente, 1, (string?)null, (int?)null), (perdido.Estado, perdido.Intentos, perdido.Error, perdido.TicketEleventa));

            // 3. Eleventa contesta tarde y la revisión termina; lo confirmado se queda: un solo ticket con su marca.
            proxy.Soltar();
            await QuietaAsync(e);
            Assert.Equal(1, await ConLaMarcaAsync(e, marca));

            // 4. Al volver: la busca por su marca, la encuentra, y no la escribe otra vez. Queda enviada con ese ticket.
            var enviada = await SegundaVidaAsync(servicio, venta);
            Assert.Equal((EstadoEnvioEleventa.Enviada, 2, (int?)ticket), (enviada.Estado, enviada.Intentos, enviada.TicketEleventa));
            Assert.Equal(1, await ConLaMarcaAsync(e, marca));
            var despues = await ComoEstaAsync(e);
            Assert.Equal((antes.Existencia - 2, antes.Tickets + 1, antes.Ventas + 1), (despues.Existencia, despues.Tickets, despues.Ventas));
        }
        finally
        {
            await SoltarAsync(proxy, primera);
        }
    }

    /// <summary>
    /// Que el límite de espera de la bandeja nunca le gane al paro (lo da la condición, no el reloj), y que el cobro no intente
    /// mandar: solo escribe la vuelta, cuando se le pide.
    /// </summary>
    private static (string, string)[] AjustesDeLaPrueba(EleventaDePrueba e) =>
        [.. Ajustes(e.Servidor), ("Eleventa:SegundosMaximos", "3600"), ("Eleventa:SegundosAlCobrar", "0")];

    /// <summary>La primera vida: el mismo servicio y la misma base, pero hacia eleventa por el intermediario, y con su registro en memoria.</summary>
    private static WebApplicationFactory<Program> PrimeraVida(ServicioDePrueba servicio, ProxyFirebird proxy, RegistroEnMemoria registro) =>
        servicio.Fabrica.WithWebHostBuilder(b =>
        {
            b.UseSetting("Eleventa:Servidor", "127.0.0.1").UseSetting("Eleventa:Puerto", proxy.Puerto.ToString(CultureInfo.InvariantCulture));
            b.ConfigureTestServices(s => s.AddSingleton<ILoggerProvider>(registro));
        });

    /// <summary>
    /// Cobra dos plumas en la primera vida, le pide la vuelta a la bandeja y espera a que el intermediario retenga lo que contesta
    /// eleventa en cuanto pasa <paramref name="disparador"/>. Regresa la venta y su marca en eleventa.
    /// </summary>
    private static async Task<(Guid Venta, DateTime Marca)> CobrarYRetenerAsync(ServicioDePrueba servicio, WebApplicationFactory<Program> primera,
        ProxyFirebird proxy, string disparador)
    {
        // Antes del cobro: si la bandeja ya iba a mandarla, el intermediario la detiene igual.
        proxy.Disparador = disparador;
        var c = await AbrirAsync(primera.CreateClient(), await MapearAsync(servicio));
        var venta = (await CobrarAsync(c, plumas: 2)).VentaId!.Value;
        Assert.Equal(System.Net.HttpStatusCode.Accepted, (await c.Http.PostAsync("api/eleventa/enviar", null)).StatusCode);
        var limite = DateTime.UtcNow + Tope;
        while (proxy.Disparador is not null)
        {
            if (DateTime.UtcNow > limite)
                Assert.Fail($"El proxy nunca retuvo \"{disparador}\".");
            await Task.Delay(50);
        }
        return (venta, await MarcaAsync(servicio, venta));
    }

    /// <summary>La marca de la venta en eleventa, como la arma el puente: la hora en que se creó aquí, en diezmilésimas de segundo.</summary>
    private static async Task<DateTime> MarcaAsync(ServicioDePrueba servicio, Guid venta)
    {
        await using var db = servicio.Base();
        var creada = HoraMexico.ALocal(await db.Ventas.AsNoTracking().Where(v => v.Id == venta).Select(v => v.CreadaUtc).SingleAsync());
        return new DateTime(creada.Ticks - creada.Ticks % 1000);
    }

    /// <summary>
    /// La segunda vida: el anfitrión de siempre (directo a eleventa) arranca, y su primera vuelta manda lo pendiente. No se le pide
    /// otra vuelta: así, al terminar, su bandeja no está revisando nada con eleventa. Lee el envío con el candado de la bandeja.
    /// </summary>
    private static async Task<EnvioAEleventa> SegundaVidaAsync(ServicioDePrueba servicio, Guid venta)
    {
        var segunda = servicio.Fabrica.Services;
        await EsperarAsync(() => EnvioAsync(servicio, venta), x => x.Estado != EstadoEnvioEleventa.Pendiente);
        return await SinIntentoAMediasAsync(segunda, () => EnvioAsync(servicio, venta));
    }

    private static async Task<EnvioAEleventa> EnvioAsync(ServicioDePrueba servicio, Guid venta)
    {
        await using var db = servicio.Base();
        return await db.EnviosAEleventa.AsNoTracking().SingleAsync(x => x.Tipo == TipoEnvioEleventa.Venta && x.VentaId == venta);
    }

    /// <summary>Los renglones de la caja con esa marca, abiertos o cerrados (la búsqueda del puente pide además que esté cerrado).</summary>
    private static async Task<int> ConLaMarcaAsync(EleventaDePrueba e, DateTime marca) => Convert.ToInt32(await e.ValorAsync(
        "SELECT COUNT(*) FROM VENTATICKETS WHERE CAJA_ID = @caja AND CREADO_EN = @creada", ("caja", CajaEleventa), ("creada", marca)));

    private static async Task<int?> TicketConLaMarcaAsync(EleventaDePrueba e, DateTime marca) => await e.ValorAsync(
        "SELECT ID FROM VENTATICKETS WHERE CAJA_ID = @caja AND CREADO_EN = @creada", ("caja", CajaEleventa), ("creada", marca)) is { } id
        ? Convert.ToInt32(id) : null;

    /// <summary>Las transacciones de otras conexiones (la de la prueba no cuenta).</summary>
    private static async Task<int> TransaccionesAsync(EleventaDePrueba e) => Convert.ToInt32(await e.ValorAsync(
        "SELECT COUNT(*) FROM MON$TRANSACTIONS WHERE MON$ATTACHMENT_ID <> CURRENT_CONNECTION"));

    /// <summary>Las conexiones de otros por la red (ni la de la prueba ni las internas del servidor).</summary>
    private static async Task<int> ConexionesAsync(EleventaDePrueba e) => Convert.ToInt32(await e.ValorAsync(
        "SELECT COUNT(*) FROM MON$ATTACHMENTS WHERE MON$ATTACHMENT_ID <> CURRENT_CONNECTION AND MON$REMOTE_PROTOCOL IS NOT NULL"));

    /// <summary>Que la escritura que siguió sola ya terminó: ni transacciones ni conexiones de otros en eleventa.</summary>
    private static async Task QuietaAsync(EleventaDePrueba e)
    {
        var limite = DateTime.UtcNow + Tope;
        while (true)
        {
            var (transacciones, conexiones) = (await TransaccionesAsync(e), await ConexionesAsync(e));
            if (transacciones == 0 && conexiones == 0)
                return;
            if (DateTime.UtcNow > limite)
                Assert.Fail($"Eleventa no quedó quieta: {transacciones} transacciones, {conexiones} conexiones.");
            await Task.Delay(50);
        }
    }

    /// <summary>Lo de eleventa que una venta mueve: la existencia de la pluma, los tickets y sus artículos, y lo acumulado en los turnos.</summary>
    private sealed record ComoEsta(double Existencia, int Tickets, int Articulos, int Turnos, int Ventas, double Acumulado);

    private static async Task<ComoEsta> ComoEstaAsync(EleventaDePrueba e) => new(
        Convert.ToDouble(await e.ValorAsync("SELECT CANTIDAD_ACTUAL FROM INVENTARIO_BALANCES WHERE PRODUCTO_ID = 10")),
        Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS")),
        Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS")),
        Convert.ToInt32(await e.ValorAsync("SELECT COUNT(*) FROM TURNOS")),
        Convert.ToInt32(await e.ValorAsync("SELECT COALESCE(SUM(NUMERO_VENTAS), 0) FROM TURNOS")),
        Convert.ToDouble(await e.ValorAsync("SELECT COALESCE(SUM(ACUMULADO_VENTAS), 0) FROM TURNOS")));

    /// <summary>
    /// Pase lo que pase en la prueba: lo retenido se suelta, la primera vida se detiene y el intermediario cierra sus conexiones. Si
    /// una aserción falla con la respuesta retenida, la base de eleventa no se podría borrar, y la falla se leería como «en uso» en
    /// vez de lo que de verdad falló.
    /// </summary>
    private static async Task SoltarAsync(ProxyFirebird proxy, WebApplicationFactory<Program> primera)
    {
        proxy.Soltar();
        await primera.DisposeAsync();
        proxy.Dispose();
    }
}
