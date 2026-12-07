using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// La marca de 15 minutos por la bandeja (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 4): una caja que manda por la bandeja
/// más de 15 minutos de un turno mientras latía con la caja principal a la vista deja el turno marcado una vez, «Por revisar», y el corte
/// del día lo avisa.
/// <list type="bullet">
/// <item>se cuenta con lo que ya está guardado del turno, cada vez que llega algo, por tramo de latido (del primero al último, con un minuto
/// de holgura) y sumando los tramos: da lo mismo el orden en que suba;</item>
/// <item>todo con el reloj de la caja, adelantado o atrasado;</item>
/// <item>sin latido que cuente (sin reloj, en red lenta, o de antes de reiniciar el servicio) no hay marca;</item>
/// <item>la marca va con <see cref="AccionControlada.CorteZ"/> y sin monto, pero no es un corte: no avisa por Telegram como diferencia ni
/// cambia el corte del día ni el historial de cortes.</item>
/// </list>
/// </summary>
public sealed class BandejaConLatidoTests : IAsyncLifetime
{
    private static readonly TimeSpan CadaLatido = TimeSpan.FromSeconds(20);
    private readonly RelojDePrueba _reloj = RelojDePrueba.AlMediodia();
    private ServicioDePrueba _servicio = null!;
    private WebApplicationFactory<Program> _red = null!;
    private Guid _sucursal, _cajero, _dueno;
    private string _nombreCajero = "";

    /// <summary>El minuto 0 de lo que pasa en la caja, con su reloj: media hora antes de la hora del servicio (y lo que vaya adelantada).</summary>
    private DateTime _cero;

    public async Task InitializeAsync()
    {
        _servicio = await ServicioDePrueba.CrearAsync(s => _reloj.UsarEnElServicio(s));
        _red = _servicio.ConDirecciones();
        _cero = _reloj.AhoraUtc.AddMinutes(-30);
        await using var db = _servicio.Base();
        _sucursal = (await db.Sucursales.FirstAsync()).Id;
        var cajero = await db.Usuarios.SingleAsync(u => u.NombreUsuario == "cajero");
        (_cajero, _nombreCajero) = (cajero.Id, cajero.Nombre);
        _dueno = (await db.Usuarios.SingleAsync(u => u.NombreUsuario == "dueno")).Id;
    }

    public async Task DisposeAsync() => await _servicio.DisposeAsync();

    /// <summary>La hora en la caja, a tantos minutos de su minuto 0.</summary>
    private DateTime C(double minutos) => _cero.AddMinutes(minutos);

    private static async Task<T> Leer<T>(HttpResponseMessage r)
    {
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        return (await r.Content.ReadFromJsonAsync<T>())!;
    }

    private static string Fecha(DateOnly fecha) => fecha.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Una caja nueva de otra PC, con su llave por TLS.</summary>
    private sealed record CajaNueva(Guid Id, string Nombre, string Llave, HttpClient Http);

    private async Task<CajaNueva> CajaAsync(string serie)
    {
        var alta = await Leer<AltaCajaDto>(await _red.DesdeEstaPc().PostAsJsonAsync("api/alta?tipo=caja",
            new SolicitudAltaCaja("dueno", "3333", _sucursal, null, $"Caja {serie}", serie, $"PC-{serie}")));
        return new CajaNueva(alta.Caja.Id, alta.Caja.Nombre, alta.Llave, _red.PorTls(alta.Llave));
    }

    /// <summary>Su latido cada 20 s, de <paramref name="desde"/> a <paramref name="hasta"/>, con su reloj (o sin decirlo) y, si se pide, «lenta».</summary>
    private static async Task LatirAsync(CajaNueva caja, DateTime desde, DateTime hasta, bool lenta = false, bool conReloj = true)
    {
        for (var hora = desde; hora <= hasta; hora += CadaLatido)
        {
            var reloj = conReloj ? $"&reloj={Uri.EscapeDataString(hora.ToString("O", CultureInfo.InvariantCulture))}" : "";
            Assert.True((await caja.Http.GetAsync($"api/estado?caja={caja.Id}&porSubir=0&conError=0{reloj}{(lenta ? "&lenta=1" : "")}")).IsSuccessStatusCode);
        }
    }

    private static async Task SubirAsync<T>(HttpClient http, string ruta, T cuerpo)
    {
        var r = await http.PostAsJsonAsync(ruta, cuerpo);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
    }

    /// <summary>El turno que el cajero abrió sin conexión a esa hora (de la caja), como sube con la bandeja.</summary>
    private Task AbrirAsync(HttpClient http, Guid cajaId, Guid turno, DateTime cuando) =>
        SubirAsync(http, "api/bandeja/turnos", new TurnoContingenciaDto(turno, cajaId, _cajero, 50000, cuando));

    /// <summary>Una entrada de efectivo del cajero sin conexión a esa hora (de la caja).</summary>
    private MovimientoContingenciaDto Entrada(DateTime cuando) => new(Guid.NewGuid(), TipoMovimientoCaja.Entrada, 1000, "Cambio de prueba", _cajero, cuando);

    private static Task SubirAsync(HttpClient http, Guid turno, MovimientoContingenciaDto m) => SubirAsync(http, $"api/bandeja/turnos/{turno}/movimientos", m);

    /// <summary>Las marcas de la bandeja de esa caja (por cómo empiezan: una con otra llave también se vería).</summary>
    private async Task<List<Bitacora>> MarcasAsync(Guid cajaId)
    {
        await using var db = _servicio.Base();
        return await db.Bitacora.AsNoTracking().Where(b => b.CajaId == cajaId && b.Detalle.StartsWith(MarcaDeLaBandeja.Inicio)).ToListAsync();
    }

    /// <summary>
    /// La cuenta, sola: en cada tramo, del primero al último de lo que cae en él con un minuto de holgura a cada lado (justo el minuto cuenta;
    /// un segundo más, no); se suman los tramos; lo de entre tramos no cuenta; el orden no importa.
    /// </summary>
    [Fact]
    public void Cuenta_del_primero_al_ultimo_de_cada_tramo_con_un_minuto_de_holgura()
    {
        var cero = new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc);
        DateTime M(double minutos) => cero.AddMinutes(minutos);
        List<PresenciaCajas.Tramo> tramos = [new(M(10), M(14)), new(M(30), M(40))];

        Assert.Equal(TimeSpan.FromMinutes(6), BandejaConLatido.ConLatido([M(9), M(15)], tramos));
        Assert.Equal(TimeSpan.Zero, BandejaConLatido.ConLatido([M(9).AddSeconds(-1), M(15).AddSeconds(1)], tramos));
        Assert.Equal(TimeSpan.FromMinutes(4 + 10), BandejaConLatido.ConLatido([M(40), M(20), M(10), M(30), M(14), M(25)], tramos));
        Assert.Equal(TimeSpan.Zero, BandejaConLatido.ConLatido([], tramos));
        Assert.Equal(TimeSpan.Zero, BandejaConLatido.ConLatido([M(10), M(14)], []));
    }

    /// <summary>
    /// La caja late del minuto 0 al 20 y sube el turno abierto en el 0, una entrada en el 8 y otra en el 16: la marca sale al tercer envío
    /// (16 minutos), una sola aunque siga llegando o algo suba otra vez, con el reloj de la caja igual, adelantado o atrasado 5 minutos. Va
    /// a nombre del cajero, «Por revisar», sin monto, con su detalle que dice el turno; el corte del día la avisa, «Para revisar hoy» y el
    /// «!» la traen, y en la bitácora se ve sin Excel.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-5)]
    public async Task Mas_de_15_minutos_por_la_bandeja_con_latido_marcan_el_turno_una_vez(int adelanto)
    {
        _cero = _cero.AddMinutes(adelanto);
        var q = await CajaAsync("Q");
        // Las pantallas del dueño, en el mismo servidor que vio el latido (sin dirección: las pruebas).
        var local = _red.CreateClient();
        Task<List<AvisoDto>?> AvisosAsync() => local.GetFromJsonAsync<List<AvisoDto>>($"api/sucursales/{_sucursal}/avisos?cajaId={q.Id}&usuarioId={_dueno}");
        await LatirAsync(q, C(0), C(20));

        var turno = Guid.NewGuid();
        await AbrirAsync(q.Http, q.Id, turno, C(0));
        Assert.Empty(await MarcasAsync(q.Id));
        await SubirAsync(q.Http, turno, Entrada(C(8)));
        Assert.Empty(await MarcasAsync(q.Id));
        Assert.DoesNotContain((await AvisosAsync())!, a => a.Modulo == ModulosDeAvisos.Control.Clave && a.Nivel == NivelAviso.Atencion);
        var tercera = Entrada(C(16));
        await SubirAsync(q.Http, turno, tercera);
        var marca = Assert.Single(await MarcasAsync(q.Id));

        await SubirAsync(q.Http, turno, Entrada(C(17)));
        await SubirAsync(q.Http, turno, tercera);
        Assert.Equal([marca.Id], (await MarcasAsync(q.Id)).Select(b => b.Id));

        var abierto = HoraMexico.ALocal(C(0)).ToString("dd/MM 'a las' HH:mm", CultureInfo.InvariantCulture);
        var texto = $"la {q.Nombre} trabajó más de 15 min del turno de {_nombreCajero} (abierto el {abierto}) sin conexión mientras latía con la caja principal a la vista.";
        Assert.Equal((MarcaDeLaBandeja.Id(turno), _sucursal, AccionControlada.CorteZ, ResultadoBitacora.PorRevisar, (long?)null, (Guid?)_cajero, (Guid?)null, true),
            (marca.Id, marca.SucursalId, marca.Accion, marca.Resultado, marca.MontoCentavos, marca.UsuarioId, marca.VentaId, marca.EnContingencia));
        Assert.Equal(_reloj.AhoraUtc, marca.FechaUtc);
        Assert.Equal($"{MarcaDeLaBandeja.Inicio}{texto}{RevisionDeLaBandeja.SubioSinConexion}", marca.Detalle);
        await using (var db = _servicio.Base())
        {
            var detalle = await db.DetallesBitacora.AsNoTracking().SingleAsync(d => d.BitacoraId == marca.Id);
            Assert.Equal(DetalleBitacora.MarcaDeLaBandeja, detalle.Tipo);
            Assert.Equal(turno, JsonSerializer.Deserialize<MarcaDeLaBandeja.Contenido>(detalle.Contenido, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.TurnoId);
        }

        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(_reloj.AhoraUtc));
        var dia = await Leer<CorteDelDiaDto>(await local.GetAsync($"api/cajas/{q.Id}/corte-del-dia?usuarioId={_dueno}"));
        Assert.Contains($"L{texto[1..]} Quedó «Por revisar».", dia.Avisos);
        var paraRevisar = await Leer<ParaRevisarDto>(await local.GetAsync($"api/cajas/{q.Id}/corte-del-dia/para-revisar?usuarioId={_dueno}"));
        Assert.Contains(paraRevisar.Personas.SelectMany(p => p.Renglones),
            r => r.Que == QueRevisar.PorRevisar && r.Detalle.Contains("trabajó más de 15 min del turno de", StringComparison.Ordinal));
        Assert.Contains((await AvisosAsync())!, a => a.Modulo == ModulosDeAvisos.Control.Clave && a.Nivel == NivelAviso.Atencion
            && a.Titulo.StartsWith("Hoy:", StringComparison.Ordinal));
        var bitacora = await Leer<List<BitacoraDto>>(await local.GetAsync($"api/cajas/{q.Id}/bitacora?usuarioId={_dueno}&desde={Fecha(hoy)}&hasta={Fecha(hoy)}"));
        var renglon = Assert.Single(bitacora, b => b.Id == marca.Id);
        Assert.Equal((_nombreCajero, AccionControlada.CorteZ, ResultadoBitacora.PorRevisar, (long?)null, false, marca.Detalle),
            (renglon.Usuario, renglon.Accion, renglon.Resultado, renglon.MontoCentavos, renglon.ConDetalle, renglon.Detalle));
    }

    /// <summary>
    /// Lo que sube en otro orden que como pasó se cuenta igual: el turno se abrió antes del primer latido (no cuenta), y las entradas del 20,
    /// del 12 y del 4 llegan en ese orden; la marca sale al completar los 16 minutos, con la última que llega.
    /// </summary>
    [Fact]
    public async Task Lo_que_sube_en_desorden_se_cuenta_igual()
    {
        var q = await CajaAsync("Q");
        await LatirAsync(q, C(4), C(24));
        var turno = Guid.NewGuid();
        await AbrirAsync(q.Http, q.Id, turno, C(0));
        foreach (var (minuto, marcas) in new[] { (20, 0), (12, 0), (4, 1) })
        {
            await SubirAsync(q.Http, turno, Entrada(C(minuto)));
            Assert.Equal(marcas, (await MarcasAsync(q.Id)).Count);
        }
    }

    /// <summary>Quince minutos justos no marcan (la marca es con más); lo que llega después, a la vez y por seis, entra todo y deja una sola.</summary>
    [Fact]
    public async Task Quince_minutos_justos_no_marcan_y_lo_que_llega_a_la_vez_deja_una_marca()
    {
        var q = await CajaAsync("Q");
        await LatirAsync(q, C(0), C(20));
        var turno = Guid.NewGuid();
        await AbrirAsync(q.Http, q.Id, turno, C(0));
        await SubirAsync(q.Http, turno, Entrada(C(15)));
        Assert.Empty(await MarcasAsync(q.Id));

        await Task.WhenAll(Enumerable.Range(1, 6).Select(s => SubirAsync(q.Http, turno, Entrada(C(15).AddSeconds(s)))));
        Assert.Single(await MarcasAsync(q.Id));
        await using var db = _servicio.Base();
        Assert.Equal(7, await db.MovimientosCaja.CountAsync(m => m.TurnoId == turno));
    }

    /// <summary>
    /// Lo hecho hasta un minuto antes del primer latido o después del último cuenta en su tramo (50 s: 15 min 40 s, marca); a más de un
    /// minuto, no (61 s: solo queda la entrada de en medio).
    /// </summary>
    [Fact]
    public async Task Lo_hecho_hasta_un_minuto_antes_o_despues_del_latido_cuenta_en_su_tramo()
    {
        var (q, r) = (await CajaAsync("Q"), await CajaAsync("R"));
        foreach (var (caja, segundos) in new[] { (q, 50), (r, 61) })
        {
            await LatirAsync(caja, C(1), C(15));
            var turno = Guid.NewGuid();
            await AbrirAsync(caja.Http, caja.Id, turno, C(1).AddSeconds(-segundos));
            await SubirAsync(caja.Http, turno, Entrada(C(8)));
            await SubirAsync(caja.Http, turno, Entrada(C(15).AddSeconds(segundos)));
        }
        Assert.Single(await MarcasAsync(q.Id));
        Assert.Empty(await MarcasAsync(r.Id));
    }

    /// <summary>
    /// Sin latido que cuente no hay marca, con lo mismo que marcaría: Q late sin decir su reloj; R late en red lenta; S late del 0 al 5 y del
    /// 20 al 25, y lo de en medio no cuenta (5 + 5 minutos); T late cada 20 s del 0 al 20, pero en el 7:10 dijo «lenta» y eso corta el tramo
/// aunque el siguiente llegue a tiempo (6 + 7½).
    /// </summary>
    [Fact]
    public async Task Sin_latido_que_cuente_no_hay_marca()
    {
        var (q, r, s, t) = (await CajaAsync("Q"), await CajaAsync("R"), await CajaAsync("S"), await CajaAsync("T"));
        await LatirAsync(q, C(0), C(20), conReloj: false);
        await LatirAsync(r, C(0), C(20), lenta: true);
        await LatirAsync(s, C(0), C(5));
        await LatirAsync(s, C(20), C(25));
        await LatirAsync(t, C(0), C(7));
        await LatirAsync(t, C(7).AddSeconds(10), C(7).AddSeconds(10), lenta: true);
        await LatirAsync(t, C(7).AddSeconds(20), C(20));

        foreach (var (caja, minutos) in new (CajaNueva, double[])[] { (q, [8, 16, 20]), (r, [8, 16, 20]), (s, [5, 10, 15, 20, 25]), (t, [6, 9, 16.5]) })
        {
            var turno = Guid.NewGuid();
            await AbrirAsync(caja.Http, caja.Id, turno, C(0));
            foreach (var minuto in minutos)
                await SubirAsync(caja.Http, turno, Entrada(C(minuto)));
        }
        foreach (var caja in new[] { q, r, s, t })
            Assert.Empty(await MarcasAsync(caja.Id));
    }

    /// <summary>
    /// El latido vive en la memoria del servicio: lo que sube a un servicio que se reinició (otro servidor con la misma base y la memoria
    /// vacía) no se cuenta con el latido de antes. Lo mismo, subido otra vez al que sí lo vio, marca.
    /// </summary>
    [Fact]
    public async Task Tras_reiniciar_el_servicio_lo_que_sube_no_se_cuenta_con_el_latido_de_antes()
    {
        var q = await CajaAsync("Q");
        await LatirAsync(q, C(0), C(20));
        var reiniciado = _servicio.ConDirecciones().PorTls(q.Llave);
        var turno = Guid.NewGuid();
        var tercera = Entrada(C(16));
        await AbrirAsync(reiniciado, q.Id, turno, C(0));
        await SubirAsync(reiniciado, turno, Entrada(C(8)));
        await SubirAsync(reiniciado, turno, tercera);
        Assert.Empty(await MarcasAsync(q.Id));

        await SubirAsync(q.Http, turno, tercera);
        Assert.Single(await MarcasAsync(q.Id));
    }

    /// <summary>
    /// La marca va con <see cref="AccionControlada.CorteZ"/>, pero no es un corte para lo que lee los cortes: con el umbral del corte de
    /// Telegram en cero, el corte de verdad del turno (con 1 peso de diferencia) avisa y la marca no; el corte del día (salvo su aviso) y el
    /// historial de cortes quedan iguales, no hay otro corte, y el día no cambia de cerrado.
    /// </summary>
    [Fact]
    public async Task La_marca_no_es_un_corte_para_lo_que_lee_los_cortes()
    {
        await using (var db = _servicio.Base())
        {
            db.ChatsTelegram.Add(new ChatTelegram { UsuarioId = _dueno, ChatId = 6161, VinculadoUtc = _reloj.AhoraUtc });
            if (await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == _sucursal) is { } ya)
                ya.UmbralCorteCentavos = 0;
            else
                db.ConfiguracionesSucursal.Add(new ConfiguracionSucursal { SucursalId = _sucursal, UmbralCorteCentavos = 0 });
            await db.SaveChangesAsync();
        }
        var q = await CajaAsync("Q");
        var turno = Guid.NewGuid();
        await AbrirAsync(q.Http, q.Id, turno, C(0));
        await SubirAsync(q.Http, turno, Entrada(C(5)));
        await SubirAsync(q.Http, $"api/bandeja/turnos/{turno}/corte-z", new CorteContingenciaDto(Guid.NewGuid(), _cajero, null, C(20), ContadoCentavos: 50000 + 1000 + 100));
        Assert.Empty(await MarcasAsync(q.Id));

        // Las pantallas del dueño, en el mismo servidor que vio el latido (sin dirección: las pruebas).
        var local = _red.CreateClient();
        var hoy = DateOnly.FromDateTime(HoraMexico.ALocal(_reloj.AhoraUtc));
        async Task<(CorteDelDiaDto Dia, string Cortes, bool Cerrado)> LeerAsync()
        {
            var dia = await Leer<CorteDelDiaDto>(await local.GetAsync($"api/cajas/{q.Id}/corte-del-dia?usuarioId={_dueno}"));
            var cortes = await local.GetStringAsync($"api/cajas/{q.Id}/cortes?usuarioId={_dueno}");
            await using var db = _servicio.Base();
            return (dia, cortes, await new RegistroCorteDelDia(db).CerradoAsync(_sucursal, hoy));
        }
        var antes = await LeerAsync();

        // La marca, como la escribe el servicio (una vez).
        using (var alcance = _red.Services.CreateScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var deLaBase = await db.Turnos.AsNoTracking().SingleAsync(x => x.Id == turno);
            Assert.True(await MarcaDeLaBandeja.AnotarAsync(db, deLaBase));
            Assert.False(await MarcaDeLaBandeja.AnotarAsync(db, deLaBase));
        }
        var despues = await LeerAsync();

        Assert.Equal(JsonSerializer.Serialize(antes.Dia with { Avisos = [] }), JsonSerializer.Serialize(despues.Dia with { Avisos = [] }));
        var aviso = Assert.Single(despues.Dia.Avisos.Except(antes.Dia.Avisos));
        Assert.StartsWith($"La {q.Nombre} trabajó más de 15 min del turno de {_nombreCajero}", aviso);
        Assert.Equal((antes.Cortes, antes.Cerrado), (despues.Cortes, despues.Cerrado));
        await using (var db = _servicio.Base())
        {
            Assert.Equal(1, await db.Cortes.CountAsync(c => c.TurnoId == turno));
            var delCorte = await db.Bitacora.AsNoTracking()
                .SingleAsync(b => b.CajaId == q.Id && b.Accion == AccionControlada.CorteZ && !b.Detalle.StartsWith(MarcaDeLaBandeja.Inicio));
            Assert.NotEqual(0, delCorte.MontoCentavos.GetValueOrDefault());
            Assert.True(await db.MensajesTelegram.AnyAsync(m => m.Clave == $"bitacora:{delCorte.Id}"));
            var marca = MarcaDeLaBandeja.Id(turno);
            Assert.True(await db.Bitacora.AnyAsync(b => b.Id == marca));
            Assert.False(await db.MensajesTelegram.AnyAsync(m => m.Clave == $"bitacora:{marca}"));
        }
    }
}
