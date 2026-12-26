using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Central;
using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Herramientas.Simulador;

/// <summary>Cómo corre el simulador completo con el central (Paso 7): central levantado, dos sucursales, fallas y cuadre.</summary>
public sealed record OpcionesSimuladorCentral
{
    public required string Servicio { get; init; }
    public int CajasPorSucursal { get; init; } = 2;
    public int Tickets { get; init; } = 15;
    public double Minutos { get; init; }
    public int Semilla { get; init; } = 2026;
    public TimeSpan Espera { get; init; } = TimeSpan.FromSeconds(90);
    public bool SembrarDiferencia { get; init; } = true;
}

/// <summary>Una sucursal ya arrancada con su API local, su carpeta y su fábrica de contextos.</summary>
public sealed record SucursalEnMarcha(
    string Nombre, string RutaBase, string Carpeta, Uri Url, Func<PosDbContext> Base,
    Func<bool, HttpMessageHandler> Red);

/// <summary>Resultado del escenario negativo con diferencia sembrada en la réplica.</summary>
public sealed record ResultadoDiferenciaSembrada(
    string Sucursal, bool DetectadaPorElCentral, bool DetectadaPorElCuadre,
    IReadOnlyList<string> TablasDistintas, IReadOnlyList<DiaDistinto> DiasDistintos, IReadOnlyList<string> Diferencias);

/// <summary>Lo que dejó cada sucursal en la simulación con el central.</summary>
public sealed record ResultadoSucursalCentral(
    Guid SucursalId, string Nombre, ResultadoSimulacion SimulacionCajas,
    EstadoDelCentralDto? EstadoEnTienda, EstadoDelCuadre? EstadoDelCentral, RespuestaDelCuadre? RespuestaDelCuadre,
    IReadOnlyList<string> DiferenciasConReplica);

/// <summary>Resultado completo del Paso 7 del central.</summary>
public sealed class ResultadoSimulacionCentral
{
    public List<ResultadoSucursalCentral> Sucursales { get; } = [];
    public int FallasProvocadas { get; set; }
    public List<Revision> Cuadre { get; set; } = [];
    public ResultadoDiferenciaSembrada? DiferenciaSembrada { get; set; }
    public List<string> Errores { get; } = [];

    public bool Cuadra =>
        Errores.Count == 0
        && Sucursales.Count >= 2
        && Sucursales.All(s => s.SimulacionCajas.Paso)
        && Cuadre.Count > 0 && Cuadre.All(r => r.Bien);

    public bool Paso =>
        Cuadra && (DiferenciaSembrada is null || (DiferenciaSembrada.DetectadaPorElCentral && DiferenciaSembrada.DetectadaPorElCuadre));
}

/// <summary>
/// Paso 7 (docs/prueba-sucursales-linux.md y docs/propuestas/central-subida-y-cuadre.md): levanta el central y dos sucursales simuladas
/// con sus propias cajas, provoca fallas de red/envío entre sucursal y central (y caída de red en una caja), espera a que todo suba,
/// cuadra cada sucursal contra el central y verifica la detección explícita cuando se siembra una diferencia en la réplica.
/// </summary>
public static class SimuladorCentral
{
    /// <summary>Corre el escenario completo del Paso 7 arrancando procesos reales de central y sucursales.</summary>
    public static async Task<ResultadoSimulacionCentral> CorrerAsync(OpcionesSimuladorCentral opciones, TextWriter? salida = null,
        CancellationToken ct = default)
    {
        salida ??= TextWriter.Null;
        var raiz = Path.Combine(Path.GetTempPath(), $"simulador-central-{Guid.NewGuid():N}");
        Directory.CreateDirectory(raiz);
        var carpetaCentral = Path.Combine(raiz, "central");
        var carpetaS1 = Path.Combine(raiz, "sucursal-1");
        var carpetaS2 = Path.Combine(raiz, "sucursal-2");
        Directory.CreateDirectory(carpetaCentral);
        Directory.CreateDirectory(carpetaS1);
        Directory.CreateDirectory(carpetaS2);

        ServicioLocal? central = null;
        ServicioLocal? s1 = null;
        ServicioLocal? s2 = null;
        PuenteConFallas? puente = null;
        try
        {
            salida.WriteLine("Arrancando el servidor central…");
            central = await ServicioLocal.IniciarCentralAsync(opciones.Servicio, carpetaCentral, ct);
            puente = new PuenteConFallas(central.Url);
            puente.Iniciar();

            var base1 = Path.Combine(carpetaS1, "pos.db");
            var base2 = Path.Combine(carpetaS2, "pos.db");
            await BaseDePrueba.PrepararSucursalAsync(base1, opciones.Semilla, "Sucursal Centro", "S1", carpetaS1, salida, ct);
            await BaseDePrueba.PrepararSucursalAsync(base2, opciones.Semilla + 1, "Sucursal Norte", "S2", carpetaS2, salida, ct);

            salida.WriteLine("Arrancando las dos sucursales (con subida al central encendida)…");
            s1 = await ServicioLocal.IniciarAsync(opciones.Servicio, base1, carpetaS1, prueba: false, centralActivo: true, ct: ct);
            s2 = await ServicioLocal.IniciarAsync(opciones.Servicio, base2, carpetaS2, prueba: false, centralActivo: true, ct: ct);

            var opcionesCajas = new OpcionesSimulador
            {
                Cajas = opciones.CajasPorSucursal,
                Tickets = opciones.Tickets,
                Minutos = opciones.Minutos,
                Semilla = opciones.Semilla,
                Caida = new CaidaDeRed(0.4, Tickets: Math.Max(2, opciones.Tickets / 4)),
                Espera = opciones.Espera,
            };

            HttpMessageHandler HandlerLocal(bool fondo) => PapeleriaPos.Interfaz.RedCaja.Manejador(TimeSpan.FromSeconds(fondo ? 3 : 2));
            return await ProbarSucursalesAsync(
                [
                    new("Sucursal Centro", base1, carpetaS1, s1.Url, () => new PosDbContext(BaseDeDatos.Opciones($"Data Source={base1};Pooling=False")), HandlerLocal),
                    new("Sucursal Norte", base2, carpetaS2, s2.Url, () => new PosDbContext(BaseDeDatos.Opciones($"Data Source={base2};Pooling=False")), HandlerLocal),
                ],
                puente.Url,
                carpetaCentral,
                () => new HttpClient { BaseAddress = central.Url, Timeout = TimeSpan.FromSeconds(30) },
                () => puente.Cortado = true,
                () => puente.Cortado = false,
                () => puente.FallasProvocadas,
                opcionesCajas,
                opciones.SembrarDiferencia,
                salida,
                ct);
        }
        finally
        {
            if (puente is not null)
                await puente.DisposeAsync();
            if (s1 is not null)
                await s1.DisposeAsync();
            if (s2 is not null)
                await s2.DisposeAsync();
            if (central is not null)
                await central.DisposeAsync();
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(raiz, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                salida.WriteLine($"No se pudo borrar {raiz}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Ejecuta el escenario completo sobre dos sucursales ya en marcha y un central (permite correr tanto contra procesos reales como
    /// en pruebas deterministas en memoria).
    /// </summary>
    public static async Task<ResultadoSimulacionCentral> ProbarSucursalesAsync(
        IReadOnlyList<SucursalEnMarcha> sucursales, Uri direccionCentralEnTiendas, string carpetaCentral,
        Func<HttpClient> crearClienteCentral, Action cortarCentral, Action restaurarCentral, Func<int> fallasDelCentral,
        OpcionesSimulador opcionesCajas, bool sembrarDiferencia, TextWriter salida, CancellationToken ct = default)
    {
        var resultado = new ResultadoSimulacionCentral();
        if (sucursales.Count < 2)
        {
            resultado.Errores.Add("El Paso 7 requiere al menos dos sucursales simuladas.");
            return resultado;
        }

        var enlaces = new EnlaceDeSucursales(carpetaCentral, TimeProvider.System);
        var sesiones = new List<(SucursalEnMarcha Sucursal, HttpClient Http, CajaDto CajaPrincipal, SesionDto Dueno, string LlaveEnCentral)>();

        try
        {
            // 1. Enlazar las dos sucursales contra el central (paso 4).
            foreach (var suc in sucursales)
            {
                var codigo = (await enlaces.GenerarCodigoAsync(ct: ct)).Codigo;
                using var sinLlave = new HttpClient(suc.Red(false)) { BaseAddress = suc.Url, Timeout = TimeSpan.FromSeconds(30) };
                Guid idPrincipal;
                await using (var dbSuc = suc.Base())
                    idPrincipal = await dbSuc.Cajas.AsNoTracking().Where(c => c.EsPrincipal).Select(c => c.Id).SingleAsync(ct);
                var cajaPrincipal = (await sinLlave.GetFromJsonAsync<List<CajaDto>>("api/cajas", ct))!.Single(c => c.Id == idPrincipal);
                var alta = await (await sinLlave.PostAsJsonAsync("api/alta?tipo=caja",
                        new SolicitudAltaCaja(opcionesCajas.Dueno.Usuario, opcionesCajas.Dueno.Pin, cajaPrincipal.SucursalId, cajaPrincipal.Id,
                            null, null, $"{suc.Nombre}-principal"), ct))
                    .Content.ReadFromJsonAsync<AltaCajaDto>(ct)
                    ?? throw new InvalidOperationException($"No se pudo dar de alta la principal de {suc.Nombre}.");
                var http = new HttpClient(suc.Red(false)) { BaseAddress = suc.Url, Timeout = TimeSpan.FromSeconds(30) };
                http.DefaultRequestHeaders.Add(PapeleriaPos.Interfaz.ClienteCaja.EncabezadoLlave, alta.Llave);
                var sesionResp = await http.PostAsJsonAsync("api/sesion",
                    new SolicitudEntrada(opcionesCajas.Dueno.Usuario, opcionesCajas.Dueno.Pin), ct);
                sesionResp.EnsureSuccessStatusCode();
                var dueno = (await sesionResp.Content.ReadFromJsonAsync<SesionDto>(ct))!;

                var enlaceResp = await http.PostAsJsonAsync($"api/cajas/{cajaPrincipal.Id}/central/enlace",
                    new SolicitudEnlaceDelCentral(dueno.UsuarioId, direccionCentralEnTiendas.ToString(), codigo, opcionesCajas.Dueno.Pin), ct);
                if (!enlaceResp.IsSuccessStatusCode)
                {
                    var body = await enlaceResp.Content.ReadAsStringAsync(ct);
                    throw new InvalidOperationException($"No se pudo enlazar {suc.Nombre} al central ({enlaceResp.StatusCode}): {body}");
                }
                var llaveEnCentral = LeerLlaveDelEnlace(suc.RutaBase);
                sesiones.Add((suc, http, cajaPrincipal, dueno, llaveEnCentral));
                salida.WriteLine($"Enlazada {suc.Nombre} ({cajaPrincipal.SucursalId}) con el central.");
            }

            // Esperar la subida inicial y el primer cuadre de la época antes de provocar la caída del central durante la venta del día:
            // si el corte de red ocurre justo antes de ese primer cuadre, el trabajador queda en TodaviaNo durante la pausa de reintento.
            foreach (var (suc, http, caja, dueno, _) in sesiones)
                await EsperarAlDiaAsync(suc.Nombre, http, caja, dueno, opcionesCajas.Espera, ct, esperarCuadre: true);

            // 2. Provocar falla de red hacia el central mientras ambas sucursales venden su día pico (y una caja sufre caída local).
            salida.WriteLine("Cortando enlace con el central mientras las dos sucursales venden…");
            cortarCentral();
            try
            {
                var tareas = new List<Task<ResultadoSimulacion>>();
                for (var i = 0; i < sucursales.Count; i++)
                {
                    var suc = sucursales[i];
                    var opts = opcionesCajas with { Semilla = opcionesCajas.Semilla + (i * 100) };
                    tareas.Add(new SimuladorCajas(opts, suc.Url, suc.Red)
                    {
                        Salida = salida,
                        Base = suc.Base,
                        Carpeta = Path.Combine(suc.Carpeta, "cajas"),
                        ServicioPropio = true,
                    }.CorrerAsync(ct));
                }
                var resultadosCajas = await Task.WhenAll(tareas);

                // Restaurar el central para que suban todas las ventas, devoluciones, movimientos y cortes acumulados durante el corte.
                salida.WriteLine($"Restaurando conexión con el central (fallas provocadas: {fallasDelCentral()})…");
                restaurarCentral();

                foreach (var (suc, http, caja, dueno, _) in sesiones)
                {
                    await http.PostAsJsonAsync($"api/cajas/{caja.Id}/central/reintentar", new SolicitudDelCentral(dueno.UsuarioId), ct);
                    await EsperarAlDiaAsync(suc.Nombre, http, caja, dueno, opcionesCajas.Espera, ct);
                }

                // 3. Ejecutar el cuadre de fin de día de cada sucursal contra el central y verificar paridad total.
                var paraCuadre = new List<Cuadre.SucursalEnElCentral>();
                var estadosCentral = await LeerEstadosDelCentralAsync(carpetaCentral, ct);
                using var httpCentral = crearClienteCentral();
                for (var i = 0; i < sesiones.Count; i++)
                {
                    var (suc, http, caja, dueno, llaveEnCentral) = sesiones[i];
                    await using var db = suc.Base();
                    var respCuadre = await CuadrarTiendaContraCentralAsync(db, httpCentral, llaveEnCentral, ct);
                    estadosCentral = await LeerEstadosDelCentralAsync(carpetaCentral, ct);
                    var estadoTienda = await http.GetFromJsonAsync<EstadoDelCentralDto>($"api/cajas/{caja.Id}/central?usuarioId={dueno.UsuarioId}", ct);
                    var pendientes = await LotesDeLaTienda.PendientesAsync(db, ct);
                    var difsReplica = await Cuadre.CompararTiendaYReplicaAsync(db, carpetaCentral, caja.SucursalId, ct);
                    var estadoEnCentral = estadosCentral.FirstOrDefault(e => e.Sucursal == caja.SucursalId);

                    resultado.Sucursales.Add(new ResultadoSucursalCentral(
                        caja.SucursalId, suc.Nombre, resultadosCajas[i], estadoTienda, estadoEnCentral, respCuadre, difsReplica));
                    paraCuadre.Add(new Cuadre.SucursalEnElCentral(
                        caja.SucursalId, suc.Nombre, pendientes, estadoEnCentral, difsReplica, estadoTienda, respCuadre));
                }
                resultado.FallasProvocadas = fallasDelCentral();
                resultado.Cuadre = Cuadre.RevisarCentral(paraCuadre);

                // 4. Escenario con diferencia sembrada explícita: alterar la réplica de la primera sucursal y verificar que el cuadre la detecta.
                if (sembrarDiferencia && sesiones.Count > 0)
                {
                    var primera = sesiones[0];
                    await using var db = primera.Sucursal.Base();
                    resultado.DiferenciaSembrada = await VerificarDiferenciaSembradaAsync(
                        primera.Sucursal.Nombre, primera.CajaPrincipal.SucursalId, db, carpetaCentral, httpCentral, primera.LlaveEnCentral, salida, ct);
                }
            }
            finally
            {
                restaurarCentral();
            }
        }
        finally
        {
            foreach (var (_, http, _, _, _) in sesiones)
                http.Dispose();
        }

        return resultado;
    }

    /// <summary>
    /// Siembra una diferencia explícita en la réplica de <paramref name="sucursalId"/> (altera el total de una venta en <c>replica.db</c>)
    /// y verifica que tanto el central (<see cref="RespuestaDelCuadre"/> y <see cref="EstadoDelCuadre"/>) como <see cref="Cuadre.RevisarCentral"/>
    /// la detecten de forma explícita.
    /// </summary>
    public static async Task<ResultadoDiferenciaSembrada> VerificarDiferenciaSembradaAsync(
        string nombreSucursal, Guid sucursalId, PosDbContext tienda, string carpetaCentral, HttpClient httpCentral, string llaveEnCentral,
        TextWriter salida, CancellationToken ct = default)
    {
        var archivoReplica = Path.Combine(carpetaCentral, ReplicasDelCentral.CarpetaSucursales, sucursalId.ToString("D"), ReplicasDelCentral.Archivo);
        await using (var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = archivoReplica, Pooling = false }.ToString()))
        {
            await con.OpenAsync(ct);
            await using var cmd = con.CreateCommand();
            cmd.CommandText = "UPDATE \"Ventas\" SET \"TotalCentavos\" = \"TotalCentavos\" + 500 WHERE \"Id\" = (SELECT \"Id\" FROM \"Ventas\" ORDER BY \"CreadaUtc\" DESC LIMIT 1)";
            var filas = await cmd.ExecuteNonQueryAsync(ct);
            if (filas == 0)
                throw new InvalidOperationException($"No había ventas en la réplica de {nombreSucursal} para sembrar la diferencia.");
        }

        var resp = await CuadrarTiendaContraCentralAsync(tienda, httpCentral, llaveEnCentral, ct);
        var estados = await LeerEstadosDelCentralAsync(carpetaCentral, ct);
        var estado = estados.FirstOrDefault(e => e.Sucursal == sucursalId);
        var difsReplica = await Cuadre.CompararTiendaYReplicaAsync(tienda, carpetaCentral, sucursalId, ct);
        var revisiones = Cuadre.RevisarCentral([
            new Cuadre.SucursalEnElCentral(sucursalId, nombreSucursal, 0, estado, difsReplica, RespuestaDelCuadre: resp),
            new Cuadre.SucursalEnElCentral(Guid.NewGuid(), "Control", 0, new EstadoDelCuadre(Guid.NewGuid(), "Control", DateTime.UtcNow, "cuadra", DateTime.UtcNow, false, false), []),
        ]);

        var detectadaPorCentral = resp is { Resultado: ResultadoDelCuadre.Distinto }
            && (resp.Distintas.Contains("Ventas", StringComparer.Ordinal) || resp.Dias.Count > 0)
            && estado is { Ultimo: "distinto" };
        var detectadaPorCuadre = revisiones.Any(r => !r.Bien) && difsReplica.Any(d => d.Contains("Ventas", StringComparison.Ordinal));
        salida.WriteLine($"Diferencia sembrada en {nombreSucursal}: central={detectadaPorCentral}, cuadre={detectadaPorCuadre} "
            + $"(tablas: [{string.Join(", ", resp?.Distintas ?? [])}], días: {resp?.Dias.Count ?? 0}).");

        return new ResultadoDiferenciaSembrada(
            nombreSucursal, detectadaPorCentral, detectadaPorCuadre,
            resp?.Distintas ?? [], resp?.Dias ?? [], difsReplica);
    }

    private static async Task<RespuestaDelCuadre?> CuadrarTiendaContraCentralAsync(
        PosDbContext tienda, HttpClient httpCentral, string llaveEnCentral, CancellationToken ct)
    {
        const bool piloto = false;
        var lectura = await ResumenDeLaBase.DeLaTiendaAsync(tienda, ct: ct, losDias: (conn, tx, suc) =>
            DiasDelCuadre.DeUnaLecturaAsync(conn, tx, suc, new CorteQueSeCuadra(DateTime.UtcNow, piloto), ct).GetAwaiter().GetResult());
        if (lectura is null)
            return null;
        var resumen = new ResumenDelCuadre(
            ContratoDelCuadre.Cuadre, lectura.Sucursal, lectura.Epoca, lectura.Estructura,
            ContratoDelCuadre.ProgramaDe(typeof(Cuadre).Assembly), lectura.Hasta, DateTime.UtcNow, piloto,
            lectura.Tablas, lectura.Dias);
        using var peticion = new HttpRequestMessage(HttpMethod.Post, ContratoDelCuadre.Ruta)
        {
            Content = new ByteArrayContent(ContratoDelCuadre.Comprimir(resumen)),
        };
        peticion.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        peticion.Content.Headers.ContentEncoding.Add(ContratoDeSubida.Compresion);
        peticion.Headers.Authorization = new AuthenticationHeaderValue(ContratoDeSubida.EsquemaDeLaLlave, llaveEnCentral);
        using var resp = await httpCentral.SendAsync(peticion, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<RespuestaDelCuadre>(ContratoDelCuadre.Json, ct);
    }

    private static async Task<IReadOnlyList<EstadoDelCuadre>> LeerEstadosDelCentralAsync(string carpetaCentral, CancellationToken ct)
    {
        var replicas = new ReplicasDelCentral(carpetaCentral);
        var receptor = new ReceptorDeLotes(carpetaCentral, replicas, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<ReceptorDeLotes>.Instance);
        var cuadre = new CuadreDelCentral(carpetaCentral, replicas, receptor, TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<CuadreDelCentral>.Instance);
        return await cuadre.EstadoAsync(ct);
    }

    private static async Task EsperarAlDiaAsync(string nombre, HttpClient http, CajaDto caja, SesionDto dueno, TimeSpan espera, CancellationToken ct,
        bool esperarCuadre = false)
    {
        var limite = DateTime.UtcNow + espera;
        while (true)
        {
            var estado = await http.GetFromJsonAsync<EstadoDelCentralDto>($"api/cajas/{caja.Id}/central?usuarioId={dueno.UsuarioId}", ct);
            if (estado is { Como: "AlDia", Pendientes: 0 } && (!esperarCuadre || estado.CuadreComo == "Coincide"))
                return;
            if (estado?.Como == "Detenida")
                throw new InvalidOperationException($"La subida de {nombre} se detuvo: {estado.Motivo}");
            if (DateTime.UtcNow > limite)
                throw new InvalidOperationException($"La subida de {nombre} no quedó al día en {espera.TotalSeconds:0} s (estado: {estado?.Como}, pendientes: {estado?.Pendientes}, cuadre: {estado?.CuadreComo}).");
            await Task.Delay(250, ct);
        }
    }

    // Mismo propósito que EnlaceConElCentral.Proposito en PapeleriaPos.Servicio (no se referencia desde Herramientas).
    private static readonly byte[] PropositoDelEnlace = "PapeleriaPos.Servicio/enlace-con-el-central"u8.ToArray();

    private static string LeerLlaveDelEnlace(string rutaBase)
    {
        var archivo = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rutaBase))!, "central.enlace");
        var datos = File.ReadAllBytes(archivo);
        if (OperatingSystem.IsWindows())
            datos = ProtectedData.Unprotect(datos, PropositoDelEnlace, DataProtectionScope.LocalMachine);
        using var doc = JsonDocument.Parse(datos);
        return doc.RootElement.GetProperty("Llave").GetString()
            ?? throw new InvalidOperationException($"No se encontró la llave en {archivo}.");
    }

    /// <summary>Resumen legible en Markdown para la consola o <c>--salida</c>.</summary>
    public static string InformeMarkdown(ResultadoSimulacionCentral r)
    {
        var t = new StringBuilder();
        t.AppendLine("# Simulación del central (Paso 7)");
        t.AppendLine();
        t.AppendLine(r.Cuadra ? "**Cuadra.**" : "**NO CUADRA.**");
        t.AppendLine($"Fallas provocadas hacia el central: {r.FallasProvocadas}.");
        t.AppendLine();
        foreach (var s in r.Sucursales)
        {
            t.AppendLine($"- **{s.Nombre}** (`{s.SucursalId}`): {s.SimulacionCajas.Cajas.Sum(c => c.Tickets)} tickets, "
                + $"subida={s.EstadoEnTienda?.Como}, cuadre={s.RespuestaDelCuadre?.Resultado}.");
        }
        t.AppendLine();
        t.AppendLine("## Cuadre");
        foreach (var rev in r.Cuadre)
            t.AppendLine($"- [{(rev.Bien ? "OK" : "FALLO")}] **{rev.Que}**: {string.Join(" | ", rev.Detalles)}");
        if (r.DiferenciaSembrada is { } dif)
        {
            t.AppendLine();
            t.AppendLine("## Escenario con diferencia sembrada");
            t.AppendLine($"- Sucursal: **{dif.Sucursal}**");
            t.AppendLine($"- Detectada por el central: **{dif.DetectadaPorElCentral}** (tablas: {string.Join(", ", dif.TablasDistintas)}; días: {dif.DiasDistintos.Count})");
            t.AppendLine($"- Detectada por el cuadre: **{dif.DetectadaPorElCuadre}** ({string.Join(" | ", dif.Diferencias)})");
        }
        return t.ToString();
    }

    /// <summary>Proxy HTTP ligero para provocar cortes de red/subida entre sucursales y el central.</summary>
    private sealed class PuenteConFallas(Uri destino) : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly HttpClient _http = new() { BaseAddress = destino, Timeout = TimeSpan.FromSeconds(30) };
        private readonly CancellationTokenSource _alto = new();
        private Task? _bucle;
        private int _fallas;

        public Uri Url { get; private set; } = null!;
        public volatile bool Cortado;
        public int FallasProvocadas => Volatile.Read(ref _fallas);

        public void Iniciar()
        {
            var sock = new TcpListener(IPAddress.Loopback, 0);
            sock.Start();
            var puerto = ((IPEndPoint)sock.LocalEndpoint).Port;
            sock.Stop();
            Url = new Uri($"http://127.0.0.1:{puerto}/");
            _listener.Prefixes.Add(Url.ToString());
            _listener.Start();
            _bucle = Task.Run(() => AtenderAsync(_alto.Token));
        }

        private async Task AtenderAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync().WaitAsync(ct);
                }
                catch (Exception ex) when (ex is OperationCanceledException or HttpListenerException or ObjectDisposedException)
                {
                    break;
                }
                _ = Task.Run(() => ProcesarAsync(ctx, ct), ct);
            }
        }

        private async Task ProcesarAsync(HttpListenerContext ctx, CancellationToken ct)
        {
            try
            {
                if (Cortado)
                {
                    Interlocked.Increment(ref _fallas);
                    ctx.Response.StatusCode = 503;
                    var err = Encoding.UTF8.GetBytes("{\"motivo\":\"Falla provocada por el simulador.\"}");
                    ctx.Response.ContentType = "application/json";
                    ctx.Response.ContentLength64 = err.Length;
                    await ctx.Response.OutputStream.WriteAsync(err, ct);
                    ctx.Response.Close();
                    return;
                }
                using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.HttpMethod), ctx.Request.RawUrl);
                if (ctx.Request.HasEntityBody)
                {
                    using var ms = new MemoryStream();
                    await ctx.Request.InputStream.CopyToAsync(ms, ct);
                    req.Content = new ByteArrayContent(ms.ToArray());
                    if (ctx.Request.ContentType is { } ctHeader)
                        req.Content.Headers.TryAddWithoutValidation("Content-Type", ctHeader);
                    foreach (var enc in ctx.Request.Headers.GetValues("Content-Encoding") ?? [])
                        req.Content.Headers.TryAddWithoutValidation("Content-Encoding", enc);
                }
                foreach (string? key in ctx.Request.Headers.AllKeys)
                {
                    if (key is null || key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
                        || key.Equals("Content-Encoding", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (ctx.Request.Headers.GetValues(key) is { } values)
                        req.Headers.TryAddWithoutValidation(key, values);
                }
                using var resp = await _http.SendAsync(req, ct);
                ctx.Response.StatusCode = (int)resp.StatusCode;
                if (resp.Content.Headers.ContentType is { } respCt)
                    ctx.Response.ContentType = respCt.ToString();
                var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, ct);
                ctx.Response.Close();
            }
            catch
            {
                try { ctx.Response.Abort(); } catch { }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _alto.CancelAsync();
            _listener.Stop();
            _listener.Close();
            if (_bucle is not null)
                await _bucle.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            _http.Dispose();
            _alto.Dispose();
        }
    }
}
