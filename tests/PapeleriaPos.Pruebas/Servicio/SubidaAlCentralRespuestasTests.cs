using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Servicio;
using PapeleriaPos.Servicio.Central;

namespace PapeleriaPos.Pruebas.Servicio;

/// <summary>
/// Lo que hace la tienda con cada respuesta del central (docs/propuestas/central-subida-y-cuadre.md, «La tienda manda», la tabla): un central
/// de mentiras que contesta lo que la prueba diga, y el trabajo de subida vuelta por vuelta (<see cref="SubidaAlCentral.VueltaAsync"/>).
/// Lo que hace con las respuestas del cuadre va en <c>SubidaAlCentralRespuestasTests.Cuadre.cs</c>.
/// </summary>
public sealed partial class SubidaAlCentralRespuestasTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-subida-respuestas-{Guid.NewGuid():N}");
    private ServicioDePrueba _tienda = null!;
    private readonly CentralDeMentiras _central = new();
    private EnlaceConElCentral _enlace = null!;

    public async Task InitializeAsync()
    {
        // La bandeja encendida sin enlace (Central:Bandeja): el trabajo de fondo del servicio no tiene enlace y no manda; el de la prueba, sí
        // (con el central encendido en la PC).
        _tienda = await ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, "tienda"), null, ("Central:Bandeja", "true"),
            (EnlaceConElCentral.ClaveActivo, "true"));
        _ = _tienda.Fabrica.Server;
        await using var db = _tienda.Base();
        _enlace = new EnlaceConElCentral(Path.Combine(_carpeta, "prueba.enlace"), NullLogger<EnlaceConElCentral>.Instance);
        _enlace.Guardar(new EnlaceGuardado(new Uri("http://central.prueba:5080"), "llave-de-prueba", await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), DateTime.UtcNow));
    }

    public async Task DisposeAsync()
    {
        await _tienda.DisposeAsync();
        ArchivosDePrueba.BorrarCarpeta(_carpeta);
    }

    /// <summary>
    /// Contesta con lo que haya en la cola; sin nada, acepta el lote entero. Guarda cada lote que le llega. Con los resúmenes del cuadre,
    /// igual: contesta lo que haya en su cola y, sin nada, lo de <see cref="CuadreSiNoHayCola"/>; sin eso, 404, como un central que
    /// todavía no cuadra (lo que ven las pruebas de la subida, que no hablan del cuadre).
    /// </summary>
    private sealed class CentralDeMentiras : HttpMessageHandler
    {
        public Queue<Func<LoteDeSubida, HttpResponseMessage>> Respuestas { get; } = new();
        public List<LoteDeSubida> Lotes { get; } = [];
        public bool SinRed { get; set; }
        public Queue<Func<ResumenDelCuadre, HttpResponseMessage>> Cuadres { get; } = new();
        public Func<ResumenDelCuadre, HttpResponseMessage>? CuadreSiNoHayCola { get; set; }
        public List<ResumenDelCuadre> Resumenes { get; } = [];
        /// <summary>Lo que llegó, en orden: «lote» o «cuadre».</summary>
        public List<string> Llego { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (SinRed)
                throw new HttpRequestException("Sin red");
            Assert.Equal("Bearer llave-de-prueba", request.Headers.Authorization?.ToString());
            Assert.Contains(ContratoDeSubida.Compresion, request.Content!.Headers.ContentEncoding);
            if (request.RequestUri!.AbsolutePath == ContratoDelCuadre.Ruta)
            {
                // Como lo lee el central de verdad: con sus topes y revisando la forma que pide el contrato.
                var resumen = ContratoDelCuadre.LeerResumen(ContratoDelCuadre.Descomprimir(await request.Content.ReadAsByteArrayAsync(cancellationToken)));
                Resumenes.Add(resumen);
                Llego.Add("cuadre");
                return Cuadres.TryDequeue(out var cuadre) ? cuadre(resumen)
                    : CuadreSiNoHayCola?.Invoke(resumen) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
            }
            Assert.Equal(ContratoDeSubida.RutaDeLotes, request.RequestUri.AbsolutePath);
            Llego.Add("lote");
            var lote = ContratoDeSubida.LeerLote(await ContratoDeSubida.DescomprimirAsync(await request.Content.ReadAsStreamAsync(cancellationToken), cancellationToken));
            Lotes.Add(lote);
            return Respuestas.TryDequeue(out var respuesta) ? respuesta(lote) : Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Aceptado, lote.Hasta));
        }
    }

    private sealed class Canal(HttpMessageHandler manejador) : CanalAlCentral
    {
        public override HttpClient Cliente(Uri direccion) => new(manejador, disposeHandler: false) { BaseAddress = direccion };
    }

    private static HttpResponseMessage Json<T>(HttpStatusCode codigo, T cuerpo) =>
        new(codigo) { Content = JsonContent.Create(cuerpo, options: ContratoDeSubida.Json) };

    /// <summary>Lo confirmado fuera de la base, junto al enlace de la prueba (otro trabajo, como al reiniciar, lee el mismo).</summary>
    private ConfirmadoFueraDeLaBase Fuera() => new(Path.Combine(_carpeta, "prueba.confirmado"), NullLogger<ConfirmadoFueraDeLaBase>.Instance);

    private SubidaAlCentral Subida(TimeProvider? reloj = null, ILogger<SubidaAlCentral>? log = null) => new(
        _tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), _enlace, Fuera(), new Canal(_central),
        _tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(), _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(),
        reloj ?? TimeProvider.System, log ?? NullLogger<SubidaAlCentral>.Instance);

    /// <summary>Lo que el trabajo de subida dice en el registro, para contar cuántas veces dice lo mismo.</summary>
    private sealed class RegistroDePrueba : ILogger<SubidaAlCentral>
    {
        public List<(LogLevel Nivel, string Texto)> Lineas { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lineas.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>Vueltas hasta que quede al día (o se pase de un límite): empieza por la subida completa.</summary>
    private static async Task HastaAlDiaAsync(SubidaAlCentral subida)
    {
        // Al menos una vuelta: el estado de antes puede decir «al día» aunque ya haya algo nuevo.
        var vuelta = 0;
        do
            await subida.VueltaAsync(CancellationToken.None);
        while (++vuelta < 500 && subida.Estado.Como != ComoVaLaSubida.AlDia);
        Assert.Equal(ComoVaLaSubida.AlDia, subida.Estado.Como);
    }

    /// <summary>
    /// Que la época de la base empezó hace un día: la tienda no empieza otra por su cuenta a menos de 10 minutos de la de la base
    /// (<see cref="SubidaAlCentral.EntreEpocasPropias"/>), y en la prueba la subida completa acaba de empezarla.
    /// </summary>
    private async Task EpocaDeHaceRatoAsync()
    {
        await using var db = _tienda.Base();
        await db.Instalacion.ExecuteUpdateAsync(u => u.SetProperty(i => i.EpocaDesdeUtc, DateTime.UtcNow.AddDays(-1)));
    }

    private async Task<int> MarcasAsync()
    {
        await using var db = _tienda.Base();
        return await db.PorSubir.CountAsync();
    }

    private async Task CambiarUnaMarcaAsync(string nombre)
    {
        await using var db = _tienda.Base();
        await db.Database.ExecuteSqlRawAsync("UPDATE \"Marcas\" SET \"Nombre\" = {0} WHERE \"Id\" = (SELECT \"Id\" FROM \"Marcas\" LIMIT 1)", nombre);
    }

    private async Task<IReadOnlyList<PapeleriaPos.Nucleo.Avisos.Aviso>> AvisosAsync()
    {
        await using var db = _tienda.Base();
        return (await new RegistroAvisos(db).VigentesAsync(await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db), null))
            .Where(a => a.Modulo == "central").ToList();
    }

    /// <summary>Lo que dejó la subida en la bitácora de la tienda (cuando empezó una época por su cuenta).</summary>
    private async Task<List<string>> BitacoraDelCentralAsync()
    {
        await using var db = _tienda.Base();
        return await db.Bitacora.Where(b => b.Detalle.StartsWith("Central: la tienda sube todo otra vez")).Select(b => b.Detalle).ToListAsync();
    }

    private async Task CambiarUnDepartamentoAsync(string nombre)
    {
        await using var db = _tienda.Base();
        await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Nombre\" = {0} WHERE \"Id\" = (SELECT \"Id\" FROM \"Departamentos\" LIMIT 1)", nombre);
    }

    [Fact]
    public async Task Empieza_por_la_subida_completa_y_borra_solo_lo_que_el_central_confirma()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        Assert.Equal(0, await MarcasAsync());
        Assert.Equal(0, _central.Lotes[0].Desde);
        // En orden y sin saltarse nada: cada lote empieza donde acabó el anterior, todos de la misma época.
        for (var i = 1; i < _central.Lotes.Count; i++)
            Assert.Equal((_central.Lotes[i - 1].Hasta, _central.Lotes[0].Epoca), (_central.Lotes[i].Desde, _central.Lotes[i].Epoca));
        Assert.All(_central.Lotes, l => Assert.True(l.CuantasFilas <= ContratoDeSubida.FilasPorLote));
        await using (var db = _tienda.Base())
            Assert.NotNull(await BandejaDelCentral.SubidaCompletaAsync(db));

        // Lo que cambia mientras el lote va en camino toma un número mayor: el central confirma hasta el lote, y eso se queda y sube después.
        await CambiarUnDepartamentoAsync("Uno");
        _central.Respuestas.Enqueue(l =>
        {
            CambiarUnaMarcaAsync("Mientras").GetAwaiter().GetResult();
            return Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Aceptado, l.Hasta));
        });
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(1, await MarcasAsync());
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(0, await MarcasAsync());
        Assert.Contains(_central.Lotes[^1].Tablas.SelectMany(t => t.Filas), f => f.Contains(ValorDeFila.Texto("Mientras")));
    }

    [Fact]
    public async Task Un_repetido_con_un_hasta_mayor_que_el_lote_borra_hasta_ahi()
    {
        // El contrato: «repetido» dice dónde va el central, que puede ser más que el lote (otro lote ya llegó más lejos).
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("Uno");
        _central.Respuestas.Enqueue(l =>
        {
            CambiarUnaMarcaAsync("Ya lo tenía").GetAwaiter().GetResult();
            using var db = _tienda.Base();
            return Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Repetido, BandejaDelCentral.UltimoCambioAsync(db).GetAwaiter().GetResult()));
        });
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(0, await MarcasAsync());
        await using (var db = _tienda.Base())
            Assert.Equal(await BandejaDelCentral.UltimoCambioAsync(db), await LotesDeLaTienda.ConfirmadoAsync(db, _central.Lotes[^1].Epoca));
    }

    [Fact]
    public async Task Rechazado_se_detiene_sin_borrar_nada_hasta_reintentar()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("Rechazado");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "Algo no sirve.")));

        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal((ComoVaLaSubida.Detenida, 1), (subida.Estado.Como, await MarcasAsync()));
        // En palabras del dueño, con qué hacer; lo que dijo el central va solo al registro. Y un aviso en el «!» de la caja.
        Assert.Equal(SubidaAlCentral.NoAcepto, subida.Estado.Motivo);
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal(("subida:detenida", SubidaAlCentral.NoAcepto), (aviso.Clave, aviso.Texto));
        var lotes = _central.Lotes.Count;
        Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal(lotes, _central.Lotes.Count);

        subida.Reintentar();
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal((lotes + 1, 0), (_central.Lotes.Count, await MarcasAsync()));
        // Subió: el aviso se quita solo.
        Assert.Empty(await AvisosAsync());

        // Al reiniciar el servicio (otro trabajo, sin la detenida en memoria) se reintenta solo.
        await CambiarUnDepartamentoAsync("Otra vez rechazado");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "Algo no sirve.")));
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
        var reiniciado = Subida();
        await reiniciado.VueltaAsync(CancellationToken.None);
        Assert.Equal((ComoVaLaSubida.Subiendo, 0), (reiniciado.Estado.Como, await MarcasAsync()));
    }

    [Fact]
    public async Task Cuarentena_503_401_y_sin_red_esperan_o_se_detienen_sin_borrar_nada()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("Esperando");

        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.Accepted, new RespuestaDelLote(ResultadoDelLote.Cuarentena, 0, "Estructura desconocida.")));
        Assert.Equal(SubidaAlCentral.EnCuarentena, await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal((ComoVaLaSubida.Esperando, 1), (subida.Estado.Como, await MarcasAsync()));

        _central.Respuestas.Enqueue(_ =>
        {
            var r = Json(HttpStatusCode.ServiceUnavailable, new ErrorDelCentral("Sin espacio."));
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(120));
            return r;
        });
        Assert.Equal(TimeSpan.FromSeconds(120), await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal(("Sin espacio.", 1), (subida.Estado.Motivo, await MarcasAsync()));

        // Sin red: pausas que crecen, sin rendirse.
        _central.SinRed = true;
        var pausas = new List<TimeSpan>();
        for (var i = 0; i < 8; i++)
            pausas.Add(await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal([5, 10, 20, 40, 80, 160, 300, 300], pausas.Select(p => (int)p.TotalSeconds));
        Assert.Equal((ComoVaLaSubida.SinConexion, 1), (subida.Estado.Como, await MarcasAsync()));
        _central.SinRed = false;

        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.Unauthorized, new ErrorDelCentral("Falta la llave.")));
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal((ComoVaLaSubida.Detenida, 1), (subida.Estado.Como, await MarcasAsync()));
        Assert.Equal(SubidaAlCentral.EnlazarOtraVez, subida.Estado.Motivo);
    }

    [Fact]
    public async Task Un_hueco_por_debajo_de_lo_confirmado_sube_todo_con_epoca_nueva()
    {
        // El central se restauró y perdió lo que la tienda ya había borrado de su bandeja.
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await EpocaDeHaceRatoAsync();
        var epoca = _central.Lotes[^1].Epoca;
        await CambiarUnDepartamentoAsync("Después");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.Conflict, new RespuestaDelLote(ResultadoDelLote.Hueco, 3)));

        await subida.VueltaAsync(CancellationToken.None);
        await HastaAlDiaAsync(subida);

        Assert.NotEqual(epoca, _central.Lotes[^1].Epoca);
        Assert.Equal(0, _central.Lotes.First(l => l.Epoca != epoca).Desde);
    }

    [Fact]
    public async Task Un_valor_que_no_es_del_tipo_de_su_columna_no_se_manda()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await using (var db = _tienda.Base())
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Departamentos\" SET \"Version\" = 'no es número' WHERE \"Id\" = (SELECT \"Id\" FROM \"Departamentos\" LIMIT 1)");
        var lotes = _central.Lotes.Count;

        await subida.VueltaAsync(CancellationToken.None);

        Assert.Equal((ComoVaLaSubida.Detenida, lotes), (subida.Estado.Como, _central.Lotes.Count));
        Assert.Equal(SubidaAlCentral.NoAcepto, subida.Estado.Motivo);
        Assert.DoesNotContain("no es número", Assert.Single(await AvisosAsync()).Texto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Con_una_restauracion_pendiente_o_una_base_de_otra_sucursal_no_manda()
    {
        var subida = Subida();
        var pedido = _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>().Pedido!;
        await File.WriteAllTextAsync(pedido, "{}");
        try
        {
            Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
            Assert.Equal(ComoVaLaSubida.EnPausa, subida.Estado.Como);
            Assert.Empty(_central.Lotes);
        }
        finally
        {
            File.Delete(pedido);
        }

        _enlace.Guardar(_enlace.Leer()! with { Sucursal = Guid.NewGuid() });
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
        Assert.Empty(_central.Lotes);
    }

    [Fact]
    public async Task Un_dia_sin_subir_con_algo_pendiente_avisa_y_al_subir_se_quita()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        // Dos días cerrada, sin nada que subir: la primera venta del día siguiente no avisa (cuenta desde que hay algo por subir).
        reloj.Avanzar(TimeSpan.FromDays(2));
        await subida.VueltaAsync(CancellationToken.None);
        await CambiarUnDepartamentoAsync("Pendiente");
        _central.SinRed = true;
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Empty(await AvisosAsync());

        reloj.Avanzar(SubidaAlCentral.Callada + TimeSpan.FromMinutes(1));
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal("subida:callada", Assert.Single(await AvisosAsync()).Clave);
        // Sigue sin red: el mismo aviso, no otro.
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Single(await AvisosAsync());

        _central.SinRed = false;
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Al_restaurar_un_respaldo_o_poner_una_copia_vieja_encima_se_sube_todo_sin_mandar_nada_de_la_epoca_vieja()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        // Lo que guarda un respaldo de este momento: su «confirmado» y el contador de la bandeja.
        Guid epoca;
        long confirmado, contador;
        await using (var db = _tienda.Base())
        {
            epoca = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
            (confirmado, contador) = (await LotesDeLaTienda.ConfirmadoAsync(db, epoca), await BandejaDelCentral.UltimoCambioAsync(db));
        }
        // La tienda sigue: más cambios, que suben.
        for (var i = 0; i < 3; i++)
        {
            await CambiarUnDepartamentoAsync($"Después del respaldo {i}");
            await HastaAlDiaAsync(subida);
        }

        // Alguien pone encima, a mano, la copia de antes (la misma época): regresan el «confirmado» y el contador. Y la tienda escribe algo
        // nuevo, que toma un número que el central ya tiene. Lo de fuera de la base (central.confirmado) no regresa: antes de mandar nada,
        // la tienda lo nota y sube todo con época nueva.
        await using (var db = _tienda.Base())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"sqlite_sequence\" SET \"seq\" = {0} WHERE \"name\" = 'PorSubir'", contador);
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Secuencias\" SET \"Valor\" = {0} WHERE \"Nombre\" = {1}", confirmado,
                LotesDeLaTienda.Confirmado + epoca.ToString("D"));
        }
        await CambiarUnDepartamentoAsync("Nuevo en la copia vieja");
        await EpocaDeHaceRatoAsync();
        var lotes = _central.Lotes.Count;

        await HastaAlDiaAsync(subida);

        // Nada de la época vieja salió; todo en una época nueva, desde 0, con lo nuevo adentro.
        var nuevos = _central.Lotes.Skip(lotes).ToList();
        Assert.All(nuevos, l => Assert.NotEqual(epoca, l.Epoca));
        Assert.Equal(0, nuevos[0].Desde);
        Assert.Contains(nuevos.SelectMany(l => l.Tablas).SelectMany(t => t.Filas), f => f.Contains(ValorDeFila.Texto("Nuevo en la copia vieja")));
        // Se ve en la tienda: un renglón en la bitácora; el aviso de «subiendo todo otra vez» se quitó al terminar.
        Assert.Single(await BitacoraDelCentralAsync());
        Assert.Empty(await AvisosAsync());
        // La siguiente época por su cuenta, no antes de 10 minutos (SubidaAlCentral.EntreEpocasPropias).
        reloj.Avanzar(SubidaAlCentral.EntreEpocasPropias);

        // Una copia de una época que ya pasó (con su subida completa): tampoco manda nada de ella.
        Guid otra;
        await using (var db = _tienda.Base())
        {
            otra = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Instalacion\" SET \"Epoca\" = {0}", epoca.ToString().ToUpperInvariant());
            await db.Database.ExecuteSqlRawAsync("INSERT INTO \"Secuencias\" (\"Nombre\", \"Valor\") VALUES ({0}, {1})",
                BandejaDelCentral.SubidaCompleta + epoca.ToString("D"), confirmado);
            Assert.Equal(BandejaDelCentral.QueSeEnvia.LoMarcado, (await BandejaDelCentral.QueSeEnviaAsync(db, modoPrueba: false)).Que);
        }
        await CambiarUnDepartamentoAsync("En una época que ya pasó");
        lotes = _central.Lotes.Count;
        await HastaAlDiaAsync(subida);
        Assert.All(_central.Lotes.Skip(lotes), l => Assert.True(l.Epoca != epoca && l.Epoca != otra));
        Assert.Equal(0, _central.Lotes[lotes].Desde);

        // Y restaurar un respaldo desde el POS cambia la época (paso 1): también se sube todo desde 0.
        Guid restaurada;
        await using (var db = _tienda.Base())
        {
            await IdentidadDeLaInstalacion.NuevaEpocaAsync(db);
            await db.SaveChangesAsync();
            restaurada = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
        }
        lotes = _central.Lotes.Count;
        await HastaAlDiaAsync(subida);
        Assert.Equal(0, _central.Lotes[lotes].Desde);
        Assert.NotEqual(restaurada, _central.Lotes[lotes].Epoca);
    }

    [Fact]
    public async Task Si_el_central_ya_aparto_la_epoca_de_la_base_sube_todo_con_epoca_nueva()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await EpocaDeHaceRatoAsync();
        var epoca = _central.Lotes[^1].Epoca;
        await CambiarUnDepartamentoAsync("De una época apartada");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity,
            new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, ReceptorDeLotes.DeUnaEpocaApartada, ContratoDeSubida.CodigoEpocaApartada)));
        var lotes = _central.Lotes.Count;

        await HastaAlDiaAsync(subida);

        Assert.Equal(0, await MarcasAsync());
        Assert.All(_central.Lotes.Skip(lotes + 1), l => Assert.NotEqual(epoca, l.Epoca));
        Assert.Equal(0, _central.Lotes[lotes + 1].Desde);
        Assert.Empty(await AvisosAsync());
        Assert.Contains(epoca.ToString(), Assert.Single(await BitacoraDelCentralAsync()));

        // Se reconoce por el código, no por el texto: el mismo motivo sin el código es un rechazo más, y se detiene.
        await CambiarUnDepartamentoAsync("Con el texto y sin el código");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity,
            new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, ReceptorDeLotes.DeUnaEpocaApartada)));
        Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
    }

    [Fact]
    public async Task Una_subida_completa_cortada_sigue_en_la_misma_epoca_al_reiniciar()
    {
        // Con lotes de verdad confirmados a la mitad: el servicio se reinicia (otro trabajo, sin nada en memoria) y sigue donde iba.
        var subida = Subida();
        for (var i = 0; i < 3; i++)
            await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(2, _central.Lotes.Count);
        Assert.True(await MarcasAsync() > 0);
        await using (var db = _tienda.Base())
            Assert.Null(await BandejaDelCentral.SubidaCompletaAsync(db));

        await HastaAlDiaAsync(Subida());

        Assert.True(_central.Lotes.Count > 2);
        Assert.All(_central.Lotes, l => Assert.Equal(_central.Lotes[0].Epoca, l.Epoca));
        for (var i = 1; i < _central.Lotes.Count; i++)
            Assert.Equal(_central.Lotes[i - 1].Hasta, _central.Lotes[i].Desde);
        await using (var db = _tienda.Base())
            Assert.NotNull(await BandejaDelCentral.SubidaCompletaAsync(db));
    }

    public static TheoryData<string, Func<LoteDeSubida, HttpResponseMessage>> Basura => new()
    {
        { "HTML de otro servidor", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>hola</html>", System.Text.Encoding.UTF8, "text/html") } },
        { "{}", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") } },
        { "200 vacío", _ => new HttpResponseMessage(HttpStatusCode.OK) },
        { "JSON cortado", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"resultado\":\"Aceptado\",\"hasta\":", System.Text.Encoding.UTF8, "application/json") } },
        { "aceptado sin hasta", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"resultado\":\"Aceptado\"}", System.Text.Encoding.UTF8, "application/json") } },
        { "aceptado con menos de lo mandado", l => Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Aceptado, l.Desde)) },
        { "aceptado con más de lo mandado", l => Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Aceptado, l.Hasta + 5)) },
        { "un hueco al que no le falta nada", l => Json(HttpStatusCode.Conflict, new RespuestaDelLote(ResultadoDelLote.Hueco, l.Desde)) },
        { "un resultado que no existe", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"resultado\":7,\"hasta\":999999}", System.Text.Encoding.UTF8, "application/json") } },
        { "500", _ => new HttpResponseMessage(HttpStatusCode.InternalServerError) },
        { "302 a otro lado", _ => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://8.8.8.8/") } } },
    };

    [Theory]
    [MemberData(nameof(Basura))]
    public async Task Lo_que_no_es_una_respuesta_del_central_no_borra_nada_y_espera_cada_vez_mas(string que, Func<LoteDeSubida, HttpResponseMessage> respuesta)
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        DateTime? ultima;
        await using (var db = _tienda.Base())
            ultima = await LotesDeLaTienda.UltimaSubidaAsync(db);
        await CambiarUnDepartamentoAsync("Pendiente");
        var pausas = new List<TimeSpan>();
        for (var i = 0; i < 3; i++)
        {
            _central.Respuestas.Enqueue(respuesta);
            pausas.Add(await subida.VueltaAsync(CancellationToken.None));
        }
        Assert.Equal([5, 10, 20], pausas.Select(p => (int)p.TotalSeconds));
        Assert.Equal((ComoVaLaSubida.SinConexion, 1), (subida.Estado.Como, await MarcasAsync()));
        await using (var db = _tienda.Base())
            Assert.Equal(ultima, await LotesDeLaTienda.UltimaSubidaAsync(db));
        Assert.True(que.Length > 0);
    }

    [Fact]
    public async Task Esperas_403_y_tiempo_agotado()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("Esperando");
        HttpResponseMessage Esperar(HttpStatusCode codigo, System.Net.Http.Headers.RetryConditionHeaderValue? cuanto)
        {
            var r = Json(codigo, new ErrorDelCentral("Espera."));
            r.Headers.RetryAfter = cuanto;
            return r;
        }

        // 429 sin Retry-After: un minuto. Con dos horas: a lo más una. Con 0: la pausa mínima, no de inmediato.
        _central.Respuestas.Enqueue(_ => Esperar(HttpStatusCode.TooManyRequests, null));
        Assert.Equal(TimeSpan.FromMinutes(1), await subida.VueltaAsync(CancellationToken.None));
        _central.Respuestas.Enqueue(_ => Esperar(HttpStatusCode.TooManyRequests, new(TimeSpan.FromHours(2))));
        Assert.Equal(TimeSpan.FromHours(1), await subida.VueltaAsync(CancellationToken.None));
        _central.Respuestas.Enqueue(_ => Esperar(HttpStatusCode.ServiceUnavailable, new(TimeSpan.Zero)));
        Assert.Equal(TimeSpan.FromSeconds(5), await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal((ComoVaLaSubida.Esperando, 1), (subida.Estado.Como, await MarcasAsync()));

        // Tiempo agotado: como sin red.
        _central.Respuestas.Enqueue(_ => throw new TaskCanceledException("Tiempo agotado", new TimeoutException()));
        Assert.Equal(TimeSpan.FromSeconds(5), await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal((ComoVaLaSubida.SinConexion, 1), (subida.Estado.Como, await MarcasAsync()));

        // 403: se detiene, con qué hacer.
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.Forbidden, new ErrorDelCentral("Es de otra sucursal.")));
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal((ComoVaLaSubida.Detenida, SubidaAlCentral.EnlazarOtraVez, 1), (subida.Estado.Como, subida.Estado.Motivo, await MarcasAsync()));
    }

    [Fact]
    public async Task Un_lote_que_no_se_puede_armar_se_detiene_y_dice_la_tabla()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await using (var db = _tienda.Base())
            await db.Database.ExecuteSqlRawAsync("INSERT INTO \"PorSubir\" (\"Tabla\", \"Llave\") VALUES ('EnviosAEleventa', '[\"x\"]')");
        var lotes = _central.Lotes.Count;

        await subida.VueltaAsync(CancellationToken.None);

        Assert.Equal((ComoVaLaSubida.Detenida, SubidaAlCentral.NoSeArma, lotes), (subida.Estado.Como, subida.Estado.Motivo, _central.Lotes.Count));
        Assert.Equal("subida:detenida", Assert.Single(await AvisosAsync()).Clave);
    }

    [Fact]
    public async Task Si_se_desenlaza_con_un_lote_en_camino_no_queda_un_aviso()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("En camino");
        _central.Respuestas.Enqueue(_ =>
        {
            _enlace.Borrar();
            return Json(HttpStatusCode.UnprocessableEntity, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "Algo no sirve."));
        });

        await subida.VueltaAsync(CancellationToken.None);

        Assert.Empty(await AvisosAsync());
        Assert.Equal(ComoVaLaSubida.SinEnlace, subida.Estado.Como);
    }

    [Fact]
    public async Task Un_enlace_danado_lo_dice_y_uno_que_no_se_pudo_abrir_se_reintenta()
    {
        var archivo = Path.Combine(_carpeta, "danado.enlace");
        await File.WriteAllTextAsync(archivo, "esto no es un enlace");
        var danado = new EnlaceConElCentral(archivo, NullLogger<EnlaceConElCentral>.Instance);
        var subida = new SubidaAlCentral(_tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), danado, Fuera(), new Canal(_central),
            _tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(), _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(),
            TimeProvider.System, NullLogger<SubidaAlCentral>.Instance);

        await subida.VueltaAsync(CancellationToken.None);

        Assert.Equal((ComoVaLaSubida.SinEnlace, SubidaAlCentral.EnlaceDanado), (subida.Estado.Como, subida.Estado.Motivo));
        Assert.True(danado.Danado);
        Assert.Equal("subida:enlace", Assert.Single(await AvisosAsync()).Clave);
        Assert.Empty(_central.Lotes);
    }

    [Fact]
    public async Task Un_enlace_que_ahora_no_se_pudo_abrir_no_cuenta_como_sin_enlace_y_se_vuelve_a_leer()
    {
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
            return; // root lo abre aunque no tenga permiso.
        // Ya subió y hay algo nuevo por subir.
        await HastaAlDiaAsync(Subida());
        await CambiarUnDepartamentoAsync("Pendiente sin poder leer el enlace");
        var lotes = _central.Lotes.Count;
        var archivo = Path.Combine(_carpeta, "ocupado.enlace");
        new EnlaceConElCentral(archivo, NullLogger<EnlaceConElCentral>.Instance).Guardar(_enlace.Leer()!);
        var enlace = new EnlaceConElCentral(archivo, NullLogger<EnlaceConElCentral>.Instance);
        var subida = new SubidaAlCentral(_tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), enlace, Fuera(), new Canal(_central),
            _tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(), _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(),
            TimeProvider.System, NullLogger<SubidaAlCentral>.Instance);

        // Otro lo tiene abierto (Windows) o un permiso (fuera de Windows): no es «sin enlace» (la tarjeta sigue enlazada y nada se apaga).
        FileStream? abierto = null;
        if (OperatingSystem.IsWindows())
            abierto = new FileStream(archivo, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        else
            File.SetUnixFileMode(archivo, UnixFileMode.None);
        try
        {
            Assert.Throws<EnlaceQueNoSeLeyo>(() => enlace.Leer());
            Assert.Equal((null, true), enlace.LeerSinFallar());
            Assert.False(enlace.Danado);
            Assert.Equal(TimeSpan.FromSeconds(5), await subida.VueltaAsync(CancellationToken.None));
            Assert.Equal(ComoVaLaSubida.SinConexion, subida.Estado.Como);
            // No se queda callada: anota desde cuándo hay algo por subir y, si sigue igual, avisa en la caja.
            await using (var db = _tienda.Base())
                Assert.NotNull(await LotesDeLaTienda.PendienteDesdeAsync(db));
            Assert.Empty(await AvisosAsync());
            for (var i = 1; i < SubidaAlCentral.FallasParaAvisar; i++)
                await subida.VueltaAsync(CancellationToken.None);
            Assert.Equal("subida:falla", Assert.Single(await AvisosAsync()).Clave);
            Assert.Equal(lotes, _central.Lotes.Count);
        }
        finally
        {
            abierto?.Dispose();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(archivo, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        // Ya se puede: se lee (no se quedó recordado como «sin enlace»), sube y el aviso se va.
        Assert.Equal(_enlace.Leer(), enlace.Leer());
        await HastaAlDiaAsync(subida);
        Assert.Empty(await AvisosAsync());
    }

    [Fact]
    public async Task Los_archivos_de_las_facturas_de_compra_nunca_salen_de_la_tienda()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        var archivo = System.Text.Encoding.UTF8.GetBytes("<cfdi:Comprobante>zq7-archivo-de-la-factura-9xk</cfdi:Comprobante>");
        var documento = Guid.NewGuid();
        await using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_tienda.Ruta};Foreign Keys=False;Pooling=False"))
        {
            await conexion.OpenAsync();
            await using var insertar = conexion.CreateCommand();
            insertar.CommandText = "INSERT INTO \"ComprasDocumentos\" (\"Id\", \"CompraId\", \"Nombre\", \"Tipo\", \"Contenido\", \"UsuarioId\", \"CargadoUtc\") "
                + "VALUES ($id, $compra, 'factura.xml', 'Cfdi', $contenido, $usuario, '2026-12-02 12:00:00')";
            insertar.Parameters.AddWithValue("$id", documento.ToString().ToUpperInvariant());
            insertar.Parameters.AddWithValue("$compra", Guid.NewGuid().ToString().ToUpperInvariant());
            insertar.Parameters.AddWithValue("$usuario", Guid.NewGuid().ToString().ToUpperInvariant());
            insertar.Parameters.AddWithValue("$contenido", archivo);
            await insertar.ExecuteNonQueryAsync();
        }
        Assert.False(LoQueSubeAlCentral.Sube(typeof(PapeleriaPos.Nucleo.Inventario.CompraDocumento), nameof(PapeleriaPos.Nucleo.Inventario.CompraDocumento.Contenido)));

        await HastaAlDiaAsync(subida);

        // La fila sube (su nombre, su folio, quién y cuándo), sin el archivo: ni su columna ni sus bytes en ningún lote.
        var tabla = _central.Lotes.SelectMany(l => l.Tablas).Single(t => t.Tabla == "ComprasDocumentos");
        Assert.DoesNotContain("Contenido", tabla.Columnas);
        Assert.Contains(tabla.Filas, f => f.Contains(ValorDeFila.Texto(documento.ToString().ToUpperInvariant())));
        Assert.DoesNotContain(_central.Lotes, l => System.Text.Json.JsonSerializer.Serialize(l, ContratoDeSubida.Json) is var json
            && (json.Contains("zq7-archivo", StringComparison.Ordinal) || json.Contains(Convert.ToBase64String(archivo), StringComparison.Ordinal)));
    }

    /// <summary>El archivo de lo confirmado fuera de la base de estas pruebas (el que usa <see cref="Fuera"/>).</summary>
    private string ArchivoFuera => Path.Combine(_carpeta, "prueba.confirmado");

    /// <summary>La época de la base y lo que el central le confirmó en ella.</summary>
    private async Task<(Guid Epoca, long Confirmado)> EpocaYConfirmadoAsync()
    {
        await using var db = _tienda.Base();
        var epoca = (await IdentidadDeLaInstalacion.EpocaAsync(db))!.Value;
        return (epoca, await LotesDeLaTienda.ConfirmadoAsync(db, epoca));
    }

    [Theory]
    [InlineData("lo borraron")]
    [InlineData("se dañó")]
    public async Task Si_falta_lo_confirmado_fuera_y_la_base_ya_lo_habia_escrito_se_sube_todo_sin_borrar_nada(string que)
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        var (epoca, confirmado) = await EpocaYConfirmadoAsync();
        long contador;
        await using (var db = _tienda.Base())
        {
            Assert.True(await LotesDeLaTienda.FueraEscritoAsync(db));
            contador = await BandejaDelCentral.UltimoCambioAsync(db);
        }
        for (var i = 0; i < 2; i++)
        {
            await CambiarUnDepartamentoAsync($"Después de la copia {i}");
            await HastaAlDiaAsync(subida);
        }

        // La copia vieja de la base puesta encima (la misma época) y, además, sin central.confirmado (o dañado): sin él no se sabe hasta
        // dónde confirmó el central, y la base dice que ya lo había escrito. No se sigue a ciegas: se sube todo con época nueva.
        await using (var db = _tienda.Base())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"sqlite_sequence\" SET \"seq\" = {0} WHERE \"name\" = 'PorSubir'", contador);
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Secuencias\" SET \"Valor\" = {0} WHERE \"Nombre\" = {1}", confirmado,
                LotesDeLaTienda.Confirmado + epoca.ToString("D"));
        }
        if (que == "lo borraron")
            File.Delete(ArchivoFuera);
        else
            File.WriteAllText(ArchivoFuera, "{\"Epoca\":");
        await CambiarUnDepartamentoAsync("Nuevo sin lo de fuera");
        // Recién reiniciado y con la época de la base de hace segundos: no empieza otra todavía (ni en cada arranque, si el servicio se
        // reinicia una y otra vez), y no manda nada de la época vieja.
        var antes = _central.Lotes.Count;
        var temprano = Subida();
        Assert.InRange(await temprano.VueltaAsync(CancellationToken.None), TimeSpan.FromMinutes(9), SubidaAlCentral.EntreEpocasPropias);
        Assert.Equal(ComoVaLaSubida.Esperando, temprano.Estado.Como);
        Assert.Equal(antes, _central.Lotes.Count);
        Assert.Empty(await BitacoraDelCentralAsync());
        await EpocaDeHaceRatoAsync();
        var lotes = _central.Lotes.Count;
        var reiniciado = Subida();
        await HastaAlDiaAsync(reiniciado);

        var nuevos = _central.Lotes.Skip(lotes).ToList();
        Assert.All(nuevos, l => Assert.NotEqual(epoca, l.Epoca));
        Assert.Equal(0, nuevos[0].Desde);
        Assert.Contains(nuevos.SelectMany(l => l.Tablas).SelectMany(t => t.Filas), f => f.Contains(ValorDeFila.Texto("Nuevo sin lo de fuera")));
        // Y queda escrito otra vez, con la época nueva y la de antes entre las que ya pasaron.
        var (nueva, _) = await EpocaYConfirmadoAsync();
        var leido = Fuera().Leer()!;
        Assert.Equal(nueva, leido.Epoca);
        Assert.Contains(epoca, leido.Anteriores);
    }

    [Fact]
    public async Task La_primera_vez_con_esta_version_lo_confirmado_fuera_se_crea_desde_la_base_sin_subir_todo()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        var (epoca, confirmado) = await EpocaYConfirmadoAsync();
        Assert.True(confirmado > 0);
        // Como una base que subió con una versión sin central.confirmado: ni el archivo ni la marca en la base.
        File.Delete(ArchivoFuera);
        await using (var db = _tienda.Base())
            await db.Secuencias.Where(x => x.Nombre == LotesDeLaTienda.FueraEscrito).ExecuteDeleteAsync();
        await CambiarUnDepartamentoAsync("Con la versión nueva");
        var lotes = _central.Lotes.Count;

        await HastaAlDiaAsync(Subida());

        // Sigue en la misma época, desde lo confirmado: no se subió todo.
        var nuevos = _central.Lotes.Skip(lotes).ToList();
        Assert.All(nuevos, l => Assert.Equal(epoca, l.Epoca));
        Assert.Equal(confirmado, nuevos[0].Desde);
        var (_, ahora) = await EpocaYConfirmadoAsync();
        Assert.Equal((epoca, ahora), (Fuera().Leer()!.Epoca, Fuera().Leer()!.Hasta));
        await using (var db = _tienda.Base())
            Assert.True(await LotesDeLaTienda.FueraEscritoAsync(db));
    }

    [Fact]
    public async Task Si_se_corto_entre_la_base_y_lo_de_fuera_lo_de_fuera_se_pone_al_dia_sin_subir_todo()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        var (epoca, confirmado) = await EpocaYConfirmadoAsync();
        // La base anotó lo confirmado y se cortó antes de escribir el archivo: se quedó atrás.
        File.WriteAllText(ArchivoFuera, System.Text.Json.JsonSerializer.Serialize(new LoConfirmadoFuera(epoca, 1, [])));
        await CambiarUnDepartamentoAsync("Después del corte");
        var lotes = _central.Lotes.Count;

        await HastaAlDiaAsync(Subida());

        Assert.All(_central.Lotes.Skip(lotes), l => Assert.Equal(epoca, l.Epoca));
        Assert.Equal(confirmado, _central.Lotes[lotes].Desde);
        var (_, ahora) = await EpocaYConfirmadoAsync();
        Assert.Equal(ahora, Fuera().Leer()!.Hasta);
    }

    [Fact]
    public async Task Si_no_se_puede_escribir_lo_confirmado_fuera_la_subida_sigue_y_al_rato_avisa()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        var (epoca, _) = await EpocaYConfirmadoAsync();
        // Donde va el archivo aparte hay una carpeta: no se puede escribir (en Windows, en Linux y como root).
        Directory.CreateDirectory(ArchivoFuera + ".nuevo");
        var lotes = _central.Lotes.Count;
        for (var i = 0; i < SubidaAlCentral.FallasParaAvisar; i++)
        {
            await CambiarUnDepartamentoAsync($"Sin poder escribir {i}");
            await HastaAlDiaAsync(subida);
            // Lo aceptado se da por bueno: se borran sus marcas, la última subida avanza y no se detiene.
            Assert.Equal(0, await MarcasAsync());
            Assert.NotNull(subida.Estado.UltimaSubidaUtc);
        }
        Assert.All(_central.Lotes.Skip(lotes), l => Assert.Equal(epoca, l.Epoca));
        Assert.Equal("subida:confirmado", Assert.Single(await AvisosAsync()).Clave);

        // Ya se puede: se pone al día y el aviso se va.
        Directory.Delete(ArchivoFuera + ".nuevo");
        await CambiarUnDepartamentoAsync("Ya se puede");
        await HastaAlDiaAsync(subida);
        Assert.Empty(await AvisosAsync());
        var (_, confirmado) = await EpocaYConfirmadoAsync();
        Assert.Equal(confirmado, Fuera().Leer()!.Hasta);
    }

    [Fact]
    public async Task Si_lo_confirmado_fuera_no_se_puede_abrir_no_se_manda_nada_y_no_se_queda_callada()
    {
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root")
            return; // root lo abre aunque no tenga permiso.
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        await HastaAlDiaAsync(Subida(reloj));
        await CambiarUnDepartamentoAsync("Pendiente sin poder leer");
        var lotes = _central.Lotes.Count;
        // Otro trabajo (como al reiniciar): no tiene nada recordado.
        var subida = Subida(reloj);
        FileStream? abierto = null;
        if (OperatingSystem.IsWindows())
            abierto = new FileStream(ArchivoFuera, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        else
            File.SetUnixFileMode(ArchivoFuera, UnixFileMode.None);
        try
        {
            for (var i = 0; i < SubidaAlCentral.FallasParaAvisar; i++)
            {
                await subida.VueltaAsync(CancellationToken.None);
                Assert.Equal(ComoVaLaSubida.SinConexion, subida.Estado.Como);
            }
            // No mandó nada, anotó desde cuándo hay algo por subir y avisa en la caja.
            Assert.Equal(lotes, _central.Lotes.Count);
            Assert.Equal(1, await MarcasAsync());
            await using (var db = _tienda.Base())
                Assert.NotNull(await LotesDeLaTienda.PendienteDesdeAsync(db));
            Assert.Equal("subida:falla", Assert.Single(await AvisosAsync()).Clave);
            // Y al día de no subir, también el de «un día sin subir».
            reloj.Avanzar(SubidaAlCentral.Callada + TimeSpan.FromMinutes(1));
            await subida.VueltaAsync(CancellationToken.None);
            Assert.Equal(["subida:callada", "subida:falla"], (await AvisosAsync()).Select(a => a.Clave).Order());
        }
        finally
        {
            abierto?.Dispose();
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(ArchivoFuera, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await HastaAlDiaAsync(subida);
        Assert.Empty(await AvisosAsync());
        Assert.Equal(0, await MarcasAsync());
    }

    [Fact]
    public async Task Si_un_lote_falla_al_armarse_por_algo_inesperado_se_detiene_al_rato_en_lugar_de_dar_vueltas()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("No se arma");
        // Una columna que ya no está donde la busca el lote: la lectura truena con un error de SQLite, no con LoteQueNoSeArma.
        await using (var db = _tienda.Base())
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Departamentos\" RENAME COLUMN \"Nombre\" TO \"NombreQueNoEsta\"");
        var lotes = _central.Lotes.Count;
        // Las fallas cuentan seguidas: una vuelta buena en medio, aunque no arme nada (aquí, una restauración pendiente un rato), empieza la
        // cuenta otra vez. Fallas de días distintos no se juntan.
        for (var i = 1; i < SubidaAlCentral.FallasParaAvisar; i++)
            await subida.VueltaAsync(CancellationToken.None);
        var pedido = _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>().Pedido!;
        await File.WriteAllTextAsync(pedido, "{}");
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.EnPausa, subida.Estado.Como);
        File.Delete(pedido);
        for (var i = 1; i < SubidaAlCentral.FallasParaAvisar; i++)
        {
            await subida.VueltaAsync(CancellationToken.None);
            Assert.Equal(ComoVaLaSubida.SinConexion, subida.Estado.Como);
        }
        Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
        Assert.Equal((ComoVaLaSubida.Detenida, SubidaAlCentral.NoSeArma), (subida.Estado.Como, subida.Estado.Motivo));
        Assert.Equal(lotes, _central.Lotes.Count);
        Assert.Equal(1, await MarcasAsync());
        Assert.Contains(await AvisosAsync(), a => a.Clave == "subida:detenida");
    }

    [Fact]
    public async Task Un_central_que_siempre_la_hace_subir_todo_otra_vez_la_detiene_y_nunca_empieza_dos_epocas_seguidas()
    {
        var reloj = new RelojDePrueba(DateTime.UtcNow);
        var subida = Subida(reloj);
        await HastaAlDiaAsync(subida);
        await EpocaDeHaceRatoAsync();
        var (epoca, _) = await EpocaYConfirmadoAsync();
        await CambiarUnDepartamentoAsync("Con un central que contesta mal");
        // Siempre «repetido» con un hasta que pasa de todo lo que la tienda ha marcado: cada vez, la tienda sube todo con época nueva.
        for (var i = 0; i < 100; i++)
            _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Repetido, 1_000_000_000_000)));
        var lotes = _central.Lotes.Count;
        var esperas = new List<TimeSpan>();
        for (var vuelta = 0; vuelta < 200 && subida.Estado.Como != ComoVaLaSubida.Detenida; vuelta++)
        {
            var espera = await subida.VueltaAsync(CancellationToken.None);
            if (subida.Estado.Como == ComoVaLaSubida.Esperando)
            {
                // Nunca dos épocas por su cuenta a menos de 10 minutos: espera lo que falta.
                esperas.Add(espera);
                Assert.Contains(await AvisosAsync(), a => a.Clave == "subida:epoca");
                reloj.Avanzar(espera);
            }
        }

        Assert.Equal((ComoVaLaSubida.Detenida, SubidaAlCentral.MuchasEpocas), (subida.Estado.Como, subida.Estado.Motivo));
        Assert.Equal(SubidaAlCentral.EpocasPropiasPorDia - 1, esperas.Count);
        Assert.All(esperas, e => Assert.InRange(e, TimeSpan.FromMinutes(9), SubidaAlCentral.EntreEpocasPropias));
        // Tres épocas nuevas además de la de antes, cada una con su renglón en la bitácora; nada borrado.
        Assert.Equal(SubidaAlCentral.EpocasPropiasPorDia + 1, _central.Lotes.Skip(lotes).Select(l => l.Epoca).Prepend(epoca).Distinct().Count());
        Assert.Equal(SubidaAlCentral.EpocasPropiasPorDia, (await BitacoraDelCentralAsync()).Count);
        Assert.True(await MarcasAsync() > 0);
        Assert.Contains(await AvisosAsync(), a => a.Clave == "subida:detenida");
    }

    [Fact]
    public async Task Sin_lo_de_fuera_y_sin_poder_escribirlo_sube_todo_una_vez_y_lo_dice_en_lugar_de_detenerse()
    {
        var registro = new RegistroDePrueba();
        var subida = Subida(log: registro);
        await HastaAlDiaAsync(subida);
        var (epoca, _) = await EpocaYConfirmadoAsync();
        // Falta central.confirmado (la base dice que ya lo había escrito) y, además, no se puede escribir. Al reiniciar, lo nota.
        File.Delete(ArchivoFuera);
        Directory.CreateDirectory(ArchivoFuera + ".nuevo");
        await EpocaDeHaceRatoAsync();
        subida = Subida(log: registro);
        var lotes = _central.Lotes.Count;
        for (var i = 0; i < 3; i++)
        {
            await CambiarUnDepartamentoAsync($"Sin poder escribir lo de fuera {i}");
            await HastaAlDiaAsync(subida);
        }

        // Una sola época nueva: que falte el archivo de la época que la tienda empezó no es otra copia vieja; nada de «detenida».
        var nuevas = _central.Lotes.Skip(lotes).Select(l => l.Epoca).Distinct().ToList();
        Assert.NotEqual(epoca, Assert.Single(nuevas));
        Assert.Single(await BitacoraDelCentralAsync());
        Assert.Equal(0, await MarcasAsync());
        // La caja dice la causa de verdad, desde ya: no se puede escribir el archivo.
        var aviso = Assert.Single(await AvisosAsync());
        Assert.Equal(("subida:confirmado", SubidaAlCentral.NoSeEscribeConfirmado), (aviso.Clave, aviso.Texto));
        // Y el registro lo dice una vez, no en cada vuelta.
        Assert.Single(registro.Lineas, l => l.Nivel == LogLevel.Warning && l.Texto.Contains("no se pudo escribir lo confirmado fuera"));

        // Ya se puede: se escribe con la época nueva y el aviso se va.
        Directory.Delete(ArchivoFuera + ".nuevo");
        await CambiarUnDepartamentoAsync("Ya se puede escribir");
        await HastaAlDiaAsync(subida);
        Assert.Empty(await AvisosAsync());
        Assert.Equal(nuevas[0], Fuera().Leer()!.Epoca);
        Assert.Single(await BitacoraDelCentralAsync());
    }

    [Fact]
    public async Task Una_falla_de_paso_no_la_saca_de_detenida_ni_vuelve_a_mandar_el_lote_rechazado()
    {
        var subida = Subida();
        await HastaAlDiaAsync(subida);
        await CambiarUnDepartamentoAsync("Rechazado");
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.UnprocessableEntity, new RespuestaDelLote(ResultadoDelLote.Rechazado, 0, "No.")));
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
        var lotes = _central.Lotes.Count;

        // Algo truena un rato en la base (aquí, una tabla que no está): la vuelta falla, pero sigue detenida.
        await using (var db = _tienda.Base())
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Secuencias\" RENAME TO \"SecuenciasAparte\"");
        try
        {
            Assert.Equal(SubidaAlCentral.SinNadaQueHacer, await subida.VueltaAsync(CancellationToken.None));
            Assert.Equal((ComoVaLaSubida.Detenida, SubidaAlCentral.NoAcepto), (subida.Estado.Como, subida.Estado.Motivo));
        }
        finally
        {
            await using var db = _tienda.Base();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"SecuenciasAparte\" RENAME TO \"Secuencias\"");
        }
        // Ya no truena: sigue detenida y no se manda nada hasta «Reintentar».
        await subida.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.Detenida, subida.Estado.Como);
        Assert.Equal(lotes, _central.Lotes.Count);
        Assert.Equal(1, await MarcasAsync());
        subida.Reintentar();
        await HastaAlDiaAsync(subida);
        Assert.Equal(0, await MarcasAsync());
    }

    [Fact]
    public async Task Al_reiniciar_la_primera_vuelta_buena_quita_el_aviso_de_que_no_puede_subir()
    {
        await HastaAlDiaAsync(Subida());
        // El aviso quedó de antes de reiniciar el servicio; ahora ya no hay nada por subir (no llegará otra subida aceptada que lo quite).
        await using (var db = _tienda.Base())
        {
            await new RegistroAvisos(db).PonerAsync(new PapeleriaPos.Nucleo.Avisos.AvisoNuevo(await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db),
                PapeleriaPos.Nucleo.Avisos.ModulosDeAvisos.Central.Clave, "subida:falla", PapeleriaPos.Nucleo.Avisos.NivelAviso.Atencion, "De antes", "De antes"));
            await db.SaveChangesAsync();
        }
        Assert.Single(await AvisosAsync());

        var reiniciado = Subida();
        await reiniciado.VueltaAsync(CancellationToken.None);
        Assert.Equal(ComoVaLaSubida.AlDia, reiniciado.Estado.Como);
        Assert.Empty(await AvisosAsync());
    }
}
