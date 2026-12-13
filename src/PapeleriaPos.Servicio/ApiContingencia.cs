using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PapeleriaPos.Datos;
using PapeleriaPos.Interfaz;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Ventas;
using PapeleriaPos.Servicio.Telegram;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Contingencia (entrega 3, parte 2): lo que una caja guarda para vender sin la caja principal, y la bandeja con lo que
/// hizo mientras tanto. Todo con la llave de la caja y solo para su caja.
/// </summary>
public static class ApiContingencia
{
    public static void MapearApiContingencia(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").ConErrores().SoloSuCaja();
        var bandeja = app.MapGroup("/api/bandeja").ConErrores().SoloSuCaja().AddEndpointFilter(AvisarSiNoSubeAsync);

        // La copia local completa: catálogo con existencias, usuarios (PIN como hash), sus permisos, ticket, la configuración de
        // la tienda, el último folio de la caja y lo que necesita su búsqueda (CopiaDeLaCaja). Una caja de ahora pide después solo
        // lo que cambió (ApiCopia).
        api.MapGet("/cajas/{cajaId:guid}/paquete", (Guid cajaId, PosDbContext db, CatalogoEnMemoria catalogo, VersionesDeLaCopia versiones,
            IOptions<OpcionesTicket> opciones, TimeProvider reloj, CancellationToken ct) =>
            CopiaDeLaCaja.PaqueteAsync(db, catalogo, versiones, cajaId, opciones.Value, ct, reloj));

        // Lo que lleva el turno, sin guardar un corte: la base de la cuenta que la caja lleva por su lado. Sin «Ver y cerrar el
        // corte del día», ya no da lo esperado ni la diferencia (auditoría 2, A9-07); la cuenta sin conexión de la caja sigue recibiendo lo que necesita.
        api.MapGet("/turnos/{turnoId:guid}/resumen", async (Guid turnoId, Guid? usuarioId, PosDbContext db) =>
        {
            var dto = await ApiCaja.CorteDtoAsync(db, await new RegistroCaja(db).ResumenAsync(turnoId));
            var veEsperado = usuarioId is { } id && await new ServicioControl(db).PuedeAsync(id, AccionControlada.CorteDelDia);
            return veEsperado ? dto : dto with { EsperadoCentavos = 0, ContadoCentavos = null, DiferenciaCentavos = null };
        });

        api.MapPost("/cajas/{cajaId:guid}/folio-usado", async (Guid cajaId, FolioUsadoDto f, PosDbContext db) =>
        {
            await new RegistroCaja(db).FolioUsadoAsync(cajaId, f.Folio, serie: f.Serie);
            return Results.NoContent();
        });

        // ── La bandeja: sube en el orden en que pasó ─────────────────────────────

        // Lo que se decidió con una copia vieja queda «Por revisar» (auditoría 2, 2G, A9-06): cada ruta lo revisa después de guardar lo suyo
        // (CopiaAsync), y solo con lo que se decidió sin conexión. Y cada una revisa su turno con el latido de la caja: más de 15 minutos por la
        // bandeja con la caja principal a la vista lo marca (BandejaConLatido).
        bandeja.MapPost("/turnos", async (TurnoContingenciaDto t, PosDbContext db, ILoggerFactory registros, CopiaSinVersion sinVersion, PresenciaCajas presencia) =>
        {
            // Un celular no abre turnos (R-D5), tampoco por la bandeja, que nunca usa (auditoría 2, A9-01). Se le conoce con la misma regla
            // que su copia y la administración (TipoDeEquipo): una caja de Windows nueva que abre su primer turno sin conexión sí entra,
            // porque su ventana ya dijo su impresora de tickets. Un turno que ya subió es de una caja con turnos: no es celular.
            if (await db.Cajas.FindAsync(t.CajaId) is { } caja && await TipoDeEquipo.EsCelularAsync(db, caja))
                throw new InvalidOperationException(RegistroCaja.UnCelularNoAbreTurnos(caja.Nombre));
            var turno = await new RegistroCaja(db).TurnoDeContingenciaAsync(t);
            if (turno.AbiertoEnContingencia)
            {
                await CopiaAsync(db, registros, sinVersion, turno.CajaId, "la apertura de un turno", c => c.TurnoAsync(turno, t));
                await BandejaConLatido.RevisarAsync(db, presencia, turno.Id);
            }
            return await ApiCaja.TurnoDtoAsync(db, turno);
        });

        bandeja.MapPost("/ventas", async (VentaContingenciaDto v, PosDbContext db, CatalogoEnMemoria catalogo, EnvioVentasEleventa eleventa, ILoggerFactory registros,
            TimeProvider reloj, CopiaSinVersion sinVersion, PresenciaCajas presencia) =>
        {
            var caja = await db.Cajas.FindAsync(v.CajaId) ?? throw new InvalidOperationException("La caja no existe.");
            // La serie del folio impreso: la de la caja o, en la principal, la suya para sin conexión (D7); una caja de antes no la dice.
            var serie = RegistroCaja.SerieSinConexion(caja, v.Serie);
            // Ya está (subió antes, o se cobró en línea y la caja no supo): una vez. Si es otra con el mismo Id (la caja la cobró
            // otra vez, cambiada, sin saber que la primera había quedado), no se descarta callada: queda por revisar. Si su ticket salió
            // con otro folio, la nota lo dice para que ese folio la encuentre (auditoría 2, A3-50).
            if (await db.Ventas.AsNoTracking().Include(x => x.Lineas).SingleOrDefaultAsync(x => x.Id == v.Id) is { } yaEsta)
            {
                if (!MismaVenta(yaEsta, v))
                    throw new InvalidOperationException(VentaDistinta(yaEsta, serie, v));
                await new RegistroCaja(db).FolioImpresoAsync(yaEsta.Id, serie, v.Folio);
                // La que ya subió (y la copia no se pudo revisar entonces) se revisa otra vez; la que se cobró en línea, no: no se decidió con la copia.
                if (yaEsta.EnContingencia)
                {
                    await CopiaAsync(db, registros, sinVersion, caja.Id, $"la venta {yaEsta.FolioTexto}", c => c.VentaAsync(yaEsta, v));
                    await BandejaConLatido.RevisarAsync(db, presencia, yaEsta.TurnoId);
                }
                return Results.NoContent();
            }
            var lineas = v.Lineas.Select(l => new LineaSolicitada(l.VarianteId, l.PresentacionId, l.CantidadMilesimas, l.Descripcion, l.PrecioCentavos,
                DescuentoCentesimas: l.DescuentoCentesimas, DescuentoCentavos: l.DescuentoCentavos, MotivoDescuento: l.MotivoDescuento,
                PromocionId: l.PromocionId, AhorroPromocionCentavos: l.AhorroPromocionCentavos, Promocion: l.Promocion)).ToList();
            // El precio que se cobró manda, y la promoción con que se cobró (fase 3), aunque aquí ya haya cambiado o terminado; el
            // mayoreo del cliente (el que usó la caja) solo sirve para que el ticket diga el ahorro.
            var venta = await ApiCaja.ArmarVentaAsync(db, catalogo, caja, v.TurnoId, v.CajeroId, v.Id, lineas, v.MayoreoDeCliente == true, comoSeCobro: true);
            venta.Serie = serie;
            venta.ClienteId = v.ClienteId;
            // Su nota, como se imprimió; ya se cobró, así que no se rechaza por ella.
            venta.PonerNota(NotaDelTicket.Recortada(v.Nota));
            // También va a eleventa (el piloto); su ticket ya salió con el folio de la caja, así que se manda en la vuelta.
            // Aunque el piloto sea solo en efectivo, no se rechaza: ya se cobró. Si no fue en efectivo, queda por revisar.
            await eleventa.EncolarAsync(db, venta);
            try
            {
                // Si fió: con lo que sabía la caja (una caja de antes no fía sin conexión; si llegara, se revisa con el saldo real).
                // El efectivo, exacto (2026-12-05). Si trae redondeo, la cobró una caja de antes con el redondeo al peso: se guarda como se
                // cobró, para que su corte cuadre con el cajón. Con los permisos del servicio: lo que no habría pasado queda «Por revisar»
                // (auditoría 2, A9-01), sin rechazarla.
                await new RegistroCaja(db).CobroDeContingenciaAsync(venta, v.Cobros, v.Folio, v.PagadaUtc, alPesoDeAntes: v.RedondeoCentavos is not (null or 0),
                    fiado: v.SaldoConocidoCentavos is { } conocido ? new FiadoSinConexion(conocido, v.ExcesoAutorizadoCentavos, v.VenceCredito) : null,
                    revision: RevisionDeLaVenta.De(v));
            }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
            {
                // El cobro en línea de esta misma venta (que la caja dejó de esperar) entró a la vez y primero, con el mismo Id (en línea
                // sin letra; sin conexión, con la serie de la caja): ya está, una vez.
                if (await ApiCaja.YaCobradaAsync(db, v.Id) is null)
                    throw;
                await new RegistroCaja(db).FolioImpresoAsync(v.Id, serie, v.Folio);
                return Results.NoContent();
            }
            await CopiaAsync(db, registros, sinVersion, caja.Id, $"la venta {venta.FolioTexto}", c => c.VentaAsync(venta, v));
            await BandejaConLatido.RevisarAsync(db, presencia, venta.TurnoId);
            eleventa.Despertar();
            // Cuánto tardó en subir lo que se vendió sin conexión (el piloto alfa: juntar datos).
            Registro(registros).LogInformation("Contingencia · subió la venta {Folio} de «{Caja}», cobrada sin conexión a las {Cobrada} · {Despues} después",
                venta.FolioTexto, caja.Nombre, HoraMexico.ALocal(v.PagadaUtc).ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture),
                Textos.Duracion(reloj.GetUtcNow().UtcDateTime - v.PagadaUtc));
            return Results.NoContent();
        });

        // Un abono sin conexión: se guarda siempre (ya se cobró, también en el piloto con eleventa); lo que no cuadre queda
        // por revisar.
        bandeja.MapPost("/abonos", async (AbonoContingenciaDto a, PosDbContext db, ILoggerFactory registros, CopiaSinVersion sinVersion, PresenciaCajas presencia) =>
        {
            var abono = await new RegistroCredito(db).AbonoDeContingenciaAsync(a);
            if (abono.EnContingencia)
            {
                await CopiaAsync(db, registros, sinVersion, abono.CajaId, $"el abono {abono.Folio}", c => c.AbonoAsync(abono, a));
                await BandejaConLatido.RevisarAsync(db, presencia, abono.TurnoId);
            }
            return Results.NoContent();
        });

        bandeja.MapPost("/turnos/{turnoId:guid}/movimientos", async (Guid turnoId, MovimientoContingenciaDto m, PosDbContext db, EnvioVentasEleventa eleventa,
            ILoggerFactory registros, CopiaSinVersion sinVersion, PresenciaCajas presencia) =>
        {
            // También va a eleventa (el piloto), como la que se hace en línea.
            var movimiento = await new RegistroCaja(db).MovimientoDeContingenciaAsync(turnoId, m, aEleventa: eleventa.EntraALaBandeja);
            if (movimiento.EnContingencia && await db.Turnos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == movimiento.TurnoId) is { } turno)
            {
                await CopiaAsync(db, registros, sinVersion, turno.CajaId, "una entrada o salida de efectivo", c => c.MovimientoAsync(turno, m));
                await BandejaConLatido.RevisarAsync(db, presencia, turno.Id);
            }
            eleventa.Despertar();
            Registro(registros).LogInformation("Contingencia · subió una {Que} de efectivo de {Monto} hecha sin conexión a las {Cuando}",
                m.Tipo == Nucleo.Turnos.TipoMovimientoCaja.Salida ? "salida" : "entrada", (m.MontoCentavos / 100m).ToString("$#,##0.00", CultureInfo.InvariantCulture),
                HoraMexico.ALocal(m.FechaUtc).ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture));
            return Results.NoContent();
        });

        // Lo de administración, el cierre del día o lo que no cuadra con los permisos del servicio entra «Por revisar» (auditoría 2, A9-02).
        bandeja.MapPost("/bitacora", async (BitacoraContingenciaDto b, PosDbContext db, HttpContext http, ILoggerFactory registros, CopiaSinVersion sinVersion,
            PresenciaCajas presencia) =>
        {
            var cajaId = CajaDeLaLlave(http) ?? b.CajaId;
            await new ServicioControl(db).RegistrarDeContingenciaAsync(b, cajaId);
            // Solo si quedó como lo de la caja: lo que anotó el cobro de una venta que sí quedó en línea no se guarda.
            if (await db.Bitacora.AsNoTracking().Where(x => x.Id == b.Id && x.EnContingencia).Select(x => (Guid?)x.SucursalId).FirstOrDefaultAsync() is { } sucursalId)
            {
                await CopiaAsync(db, registros, sinVersion, cajaId, "un renglón de la bitácora", c => c.RenglonAsync(b, sucursalId, cajaId));
                if (await CopiaViejaEnLaBandeja.TurnoDelRenglonAsync(db, b, cajaId) is { } turnoId)
                    await BandejaConLatido.RevisarAsync(db, presencia, turnoId);
            }
            return Results.NoContent();
        });

        bandeja.MapPost("/turnos/{turnoId:guid}/corte-z", async (Guid turnoId, CorteContingenciaDto c, PosDbContext db, ServicioRespaldos respaldos, EnvioVentasEleventa eleventa,
            ILoggerFactory registros, CopiaSinVersion sinVersion, PresenciaCajas presencia) =>
        {
            // En el piloto con eleventa la caja ya no hace el corte sin conexión (se hace en eleventa). Si llega uno (una caja
            // de antes, o de antes del piloto), ya pasó: se guarda, porque lo que la caja hizo después va en otro turno y no
            // entraría. El cierre del turno de eleventa que encola, el puente no lo manda: queda por revisar (CorteEnElPiloto).
            var guardado = await new RegistroCaja(db).CorteZDeContingenciaAsync(turnoId, c);
            // El que ya estaba porque se hizo en línea (con el mismo Id) no se decidió con la copia.
            if (guardado.EnContingencia && await db.Turnos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == guardado.TurnoId) is { } turno)
            {
                await CopiaAsync(db, registros, sinVersion, turno.CajaId, "el corte de un turno", x => x.CorteAsync(turno, c));
                await BandejaConLatido.RevisarAsync(db, presencia, turno.Id);
            }
            var corte = await ApiCaja.CorteDtoAsync(db, guardado);
            eleventa.Despertar();
            Registro(registros).LogInformation("Contingencia · subió el corte Z del turno de {Cajero}, hecho sin conexión a las {Cuando}", corte.Cajero,
                corte.FechaLocal.ToString("dd/MM HH:mm:ss", CultureInfo.InvariantCulture));
            _ = Task.Run(() => respaldos.Hacer($"z-{corte.FechaLocal:HHmm}"));
            return corte;
        });
    }

    /// <summary>Lo que sube de las cajas que vendieron sin conexión, en el registro del servicio (el piloto alfa: juntar datos).</summary>
    private static ILogger Registro(ILoggerFactory registros) => registros.CreateLogger("PapeleriaPos.Servicio.Contingencia");

    /// <summary>
    /// Con qué copia se decidió lo que acaba de guardarse (auditoría 2, 2G, A9-06: <see cref="CopiaViejaEnLaBandeja"/>): lo decidido con una
    /// copia de antes de un cambio de quien lo hizo o lo autorizó queda «Por revisar». Lo que llega sin versión (una caja de antes, o lo que ya
    /// estaba en su bandeja al actualizarla) o con la de otra base no deja nada: solo se cuenta aquí, por caja, en el registro del servicio. Si
    /// no se puede escribir, la subida falla y la caja la reintenta: lo que ya se guardó lo encuentra, y se revisa otra vez.
    /// </summary>
    private static async Task CopiaAsync(PosDbContext db, ILoggerFactory registros, CopiaSinVersion sinVersion, Guid cajaId, string que,
        Func<CopiaViejaEnLaBandeja, Task<CopiaDeLoQueSubio>> revisar)
    {
        var resultado = await revisar(new CopiaViejaEnLaBandeja(db));
        if (resultado is not (CopiaDeLoQueSubio.SinVersion or CopiaDeLoQueSubio.DeOtraBase))
            return;
        var caja = await db.Cajas.AsNoTracking().Where(c => c.Id == cajaId).Select(c => c.Nombre).FirstOrDefaultAsync() ?? cajaId.ToString();
        Registro(registros).LogInformation(
            "Contingencia · {Que} de «{Caja}» subió {Como}: no se revisa con qué copia se decidió y no deja nada por revisar. Van {Cuantas} así de esa caja desde que arrancó el servicio.",
            que, caja, resultado == CopiaDeLoQueSubio.SinVersion
                ? "sin la versión de su copia (una caja de antes, o lo que ya estaba en su bandeja al actualizarla)"
                : "con la versión de una copia más nueva que esta base (de otra base, o de antes de restaurar un respaldo)",
            sinVersion.Contar(cajaId));
    }

    /// <summary>
    /// Lo que subió es la venta que ya está: las mismas líneas (producto, presentación, cantidad, precio, lo que se ahorró por la
    /// promoción y descuento; el artículo común, por su descripción), en cualquier orden.
    /// </summary>
    private static bool MismaVenta(Venta yaEsta, VentaContingenciaDto v)
    {
        static string Clave(Guid? variante, Guid? presentacion, string descripcion, long cantidad, long precio, long promocion, int? porcentaje, long? monto) =>
            $"{variante}|{presentacion}|{(variante is null ? descripcion.Trim().ToUpperInvariant() : "")}|{cantidad}|{precio}|{promocion}|{porcentaje}|{monto}";
        var alla = yaEsta.Lineas.Select(l => Clave(l.VarianteId, l.PresentacionId, l.Descripcion, l.Cantidad.Milesimas, l.PrecioCentavos,
            l.AhorroPromocionCentavos, l.DescuentoCentesimas, l.DescuentoCentesimas is null && l.DescuentoCentavos > 0 ? l.DescuentoCentavos : null));
        // La que ya no se pudo armar con su producto entró como artículo común, con la promoción como rebaja (ArmarVentaAsync): es la misma.
        var conProducto = yaEsta.Lineas.Select(l => l.VarianteId).ToHashSet();
        var subio = v.Lineas.Select(l => conProducto.Contains(l.VarianteId)
            ? Clave(l.VarianteId, l.PresentacionId, l.Descripcion, l.CantidadMilesimas, l.PrecioCentavos,
                l.AhorroPromocionCentavos, l.DescuentoCentesimas, l.DescuentoCentesimas is null && l.DescuentoCentavos > 0 ? l.DescuentoCentavos : null)
            : l.AhorroPromocionCentavos > 0
                ? Clave(null, null, l.Descripcion, l.CantidadMilesimas, l.PrecioCentavos, 0, null, ApiCaja.RebajaComoComun(l.CantidadMilesimas, l.PrecioCentavos, l.AhorroPromocionCentavos, l.DescuentoCentesimas, l.DescuentoCentavos, l.MotivoDescuento))
                : Clave(null, null, l.Descripcion, l.CantidadMilesimas, l.PrecioCentavos, 0, l.DescuentoCentesimas,
                    l.DescuentoCentesimas is null && l.DescuentoCentavos > 0 ? l.DescuentoCentavos : null));
        return alla.Order(StringComparer.Ordinal).SequenceEqual(subio.Order(StringComparer.Ordinal));
    }

    private static string VentaDistinta(Venta yaEsta, string serie, VentaContingenciaDto v) =>
        $"La venta {yaEsta.FolioTexto} ya estaba en la caja principal ({AlertasTelegram.Dinero(yaEsta.TotalCentavos)}, "
        + $"{yaEsta.Lineas.Count} {(yaEsta.Lineas.Count == 1 ? "línea" : "líneas")}), y esta caja la cobró otra vez sin conexión con otras "
        + $"líneas, con el folio {Folios.Texto(serie, v.Folio)}: no se guardó dos veces; hay que revisarla.";

    /// <summary>La caja de la llave con que llegó (el filtro <c>SoloSuCaja</c> ya revisó que es la del cuerpo); vacía sin llave.</summary>
    private static Guid? CajaDeLaLlave(HttpContext http) =>
        http.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var valor) && valor is Guid caja ? caja : null;

    /// <summary>
    /// Si algo de la bandeja no se puede guardar, el dueño se entera por Telegram (una vez por cada cosa, aunque la caja
    /// lo reintente). Se avisa con otra conexión a la base: la de la operación quedó a medias.
    /// </summary>
    private static async ValueTask<object?> AvisarSiNoSubeAsync(EndpointFilterInvocationContext contexto, EndpointFilterDelegate siguiente)
    {
        try
        {
            return await siguiente(contexto);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            var id = contexto.Arguments.Select(a => a?.GetType().GetProperty("Id")?.GetValue(a)).OfType<Guid>().FirstOrDefault();
            Registro(contexto.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>())
                .LogWarning("Contingencia · no se pudo subir {Que} ({Id}): {Motivo} Queda en la caja y se reintenta solo.", contexto.HttpContext.Request.Path.Value, id, ex.Message);
            using var alcance = contexto.HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            if (contexto.HttpContext.Items.TryGetValue(SeguridadCajas.CajaDeLaLlave, out var valor) && valor is Guid cajaId && await db.Cajas.FindAsync(cajaId) is { } caja)
            {
                AlertasTelegram.Avisar(db, caja.SucursalId, TipoAlerta.CajaSinConexion,
                    $"No se pudo subir · {caja.Nombre}\nLo que hizo sin conexión no entró: {ex.Message}\nQueda en la caja para revisarlo y se reintenta solo.",
                    $"bandeja:{id}");
                await db.SaveChangesAsync();
            }
            throw;
        }
    }
}

/// <summary>
/// Cuántas cosas subieron de cada caja sin la versión de su copia (o con la de otra base) desde que arrancó el servicio (auditoría 2, 2G): no
/// dejan nada «por revisar» (no se sabe con qué copia se decidieron), solo se cuentan en el registro del servicio. Vive en memoria.
/// </summary>
public sealed class CopiaSinVersion
{
    private readonly ConcurrentDictionary<Guid, int> _porCaja = new();

    /// <summary>Una más de esa caja: regresa cuántas van.</summary>
    public int Contar(Guid cajaId) => _porCaja.AddOrUpdate(cajaId, 1, (_, cuantas) => cuantas + 1);

    /// <summary>Cuántas van de esa caja.</summary>
    public int Cuantas(Guid cajaId) => _porCaja.GetValueOrDefault(cajaId);
}
