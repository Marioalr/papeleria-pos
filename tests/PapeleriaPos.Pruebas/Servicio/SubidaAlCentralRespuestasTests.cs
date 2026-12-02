using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
/// </summary>
public sealed class SubidaAlCentralRespuestasTests : IAsyncLifetime
{
    private readonly string _carpeta = Path.Combine(Path.GetTempPath(), $"pos-subida-respuestas-{Guid.NewGuid():N}");
    private ServicioDePrueba _tienda = null!;
    private readonly CentralDeMentiras _central = new();
    private EnlaceConElCentral _enlace = null!;

    public async Task InitializeAsync()
    {
        // La bandeja encendida sin enlace (Central:Bandeja): el trabajo de fondo del servicio no tiene enlace y no manda; el de la prueba, sí.
        _tienda = await ServicioDePrueba.CrearEnCarpetaAsync(Path.Combine(_carpeta, "tienda"), null, ("Central:Bandeja", "true"));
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

    /// <summary>Contesta con lo que haya en la cola; sin nada, acepta el lote entero. Guarda cada lote que le llega.</summary>
    private sealed class CentralDeMentiras : HttpMessageHandler
    {
        public Queue<Func<LoteDeSubida, HttpResponseMessage>> Respuestas { get; } = new();
        public List<LoteDeSubida> Lotes { get; } = [];
        public bool SinRed { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (SinRed)
                throw new HttpRequestException("Sin red");
            Assert.Equal("Bearer llave-de-prueba", request.Headers.Authorization?.ToString());
            Assert.Contains(ContratoDeSubida.Compresion, request.Content!.Headers.ContentEncoding);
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

    private SubidaAlCentral Subida(TimeProvider? reloj = null) => new(_tienda.Fabrica.Services.GetRequiredService<IServiceScopeFactory>(), _enlace,
        new Canal(_central), _tienda.Fabrica.Services.GetRequiredService<ModoPrueba>(),
        _tienda.Fabrica.Services.GetRequiredService<RestauracionDeRespaldos>(), reloj ?? TimeProvider.System, NullLogger<SubidaAlCentral>.Instance);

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

        // Un repetido con un hasta más adelante que el lote (otro lote ya llegó más lejos): borra hasta ahí. Aquí, un cambio que se marcó
        // mientras el lote iba en camino y que el central dice tener.
        await CambiarUnDepartamentoAsync("Uno");
        _central.Respuestas.Enqueue(l =>
        {
            CambiarUnaMarcaAsync("Mientras").GetAwaiter().GetResult();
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
    public async Task Al_restaurar_un_respaldo_o_poner_una_copia_vieja_encima_se_sube_todo_sin_borrar_lo_que_no_subio()
    {
        var subida = Subida();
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
        var hastaDelCentral = _central.Lotes[^1].Hasta;

        // Alguien pone encima, a mano, la copia de antes (la misma época): regresan el «confirmado» y el contador. Y la tienda escribe algo
        // nuevo, que toma un número que el central ya tiene.
        await using (var db = _tienda.Base())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"sqlite_sequence\" SET \"seq\" = {0} WHERE \"name\" = 'PorSubir'", contador);
            await db.Database.ExecuteSqlRawAsync("UPDATE \"Secuencias\" SET \"Valor\" = {0} WHERE \"Nombre\" = {1}", confirmado,
                LotesDeLaTienda.Confirmado + epoca.ToString("D"));
        }
        await CambiarUnDepartamentoAsync("Nuevo en la copia vieja");
        Assert.True(await MarcasAsync() > 0);
        // El central, de verdad, contestaría «repetido» con donde va: la tienda no debe borrar por eso.
        _central.Respuestas.Enqueue(_ => Json(HttpStatusCode.OK, new RespuestaDelLote(ResultadoDelLote.Repetido, hastaDelCentral)));
        var lotes = _central.Lotes.Count;

        await HastaAlDiaAsync(subida);

        // Subió todo en una época nueva, desde 0, con lo nuevo adentro.
        var nuevos = _central.Lotes.Skip(lotes + 1).ToList();
        Assert.All(nuevos, l => Assert.NotEqual(epoca, l.Epoca));
        Assert.Equal(0, nuevos[0].Desde);
        Assert.Contains(nuevos.SelectMany(l => l.Tablas).SelectMany(t => t.Filas), f => f.Contains(ValorDeFila.Texto("Nuevo en la copia vieja")));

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
}
