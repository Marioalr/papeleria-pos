using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Impresion;
using PapeleriaPos.Nucleo.Configuracion;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La Configuración nueva (entrega 7, docs/propuesta-interfaz.md «Configuración»): la de la tienda, los rápidos y el ticket.
/// Leerlas es libre (todas las cajas las usan). Cambiarlas lo hace quien entró a la caja con su permiso, sin volver a
/// escribir su PIN, como «Usuarios y permisos»: cada cambio se guarda al momento y queda en la bitácora.
/// </summary>
public static class ApiConfiguracion
{
    public static void MapearApiConfiguracion(this IEndpointRouteBuilder app)
    {
        var sucursales = app.MapGroup("/api/sucursales/{sucursalId:guid}").ConErrores().SoloSuCaja();

        // Tienda, Venta y cobro y Efectivo y corte: el nombre de la entrada, las fichas de la espera, el fondo sugerido…
        sucursales.MapGet("/configuracion", (Guid sucursalId, PosDbContext db) => new RegistroConfiguracion(db).LeerAsync(sucursalId));

        // Rastreo de copias (docs/propuestas/cuenta-de-copias.md, paso 1).
        sucursales.MapGet("/rastreo-de-copias", (Guid sucursalId, PosDbContext db) => new RegistroConfiguracion(db).RastreoDeCopiasAsync(sucursalId));

        sucursales.MapGet("/ticket", async (Guid sucursalId, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
            Dto(await ConfiguracionAsync(db, sucursalId, opciones.Value)));

        // usuarioId de las solicitudes: quien entró a la caja.
        var api = app.MapGroup("/api/cajas/{cajaId:guid}/configuracion").ConErrores().SoloSuCaja();

        // Con «Configuración de la tienda».
        api.MapPut("", (Guid cajaId, SolicitudConfiguracionSucursal s, PosDbContext db) => new RegistroConfiguracion(db).GuardarAsync(cajaId, s));

        api.MapPut("/rapidos", (Guid cajaId, SolicitudRapidos s, PosDbContext db) => new RegistroConfiguracion(db).GuardarRapidosAsync(cajaId, s));

        api.MapPut("/rastreo-de-copias", (Guid cajaId, SolicitudRastreoDeCopias s, PosDbContext db) =>
            new RegistroConfiguracion(db).GuardarRastreoDeCopiasAsync(cajaId, s));

        // Con «Configurar el ticket».
        api.MapPut("/ticket/textos", async (Guid cajaId, SolicitudTextosTicket s, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
        {
            var (caja, control) = await ExigirTicketAsync(db, cajaId, s.UsuarioId);
            var configuracion = await ParaCambiarAsync(db, caja.SucursalId, opciones.Value);
            var (encabezado, pie) = (configuracion.Encabezado, configuracion.Pie);
            configuracion.CambiarTextos(s.Encabezado ?? [], s.Pie ?? []);
            var cambios = new List<string>();
            if (configuracion.Encabezado != encabezado)
                cambios.Add("el encabezado");
            if (configuracion.Pie != pie)
                cambios.Add("el pie");
            if (cambios.Count > 0)
            {
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTicket, $"Cambió {string.Join(" y ", cambios)} del ticket");
                await db.SaveChangesAsync();
            }
            return Dto(configuracion);
        });

        api.MapPut("/ticket/logo", async (Guid cajaId, SolicitudLogo s, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
        {
            var (caja, control) = await ExigirTicketAsync(db, cajaId, s.UsuarioId);
            var configuracion = await ParaCambiarAsync(db, caja.SucursalId, opciones.Value);
            if (string.IsNullOrEmpty(s.ImagenBase64))
                configuracion.QuitarLogo();
            else
            {
                var logo = LogoTicket.DesdeImagen(Convert.FromBase64String(s.ImagenBase64));
                configuracion.CambiarLogo(logo.Ancho, logo.Alto, Convert.FromBase64String(logo.BitsBase64));
            }
            control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTicket,
                string.IsNullOrEmpty(s.ImagenBase64) ? "Quitó el logotipo del ticket" : "Cambió el logotipo del ticket");
            await db.SaveChangesAsync();
            return Dto(configuracion);
        });

        // «Al cobrar»: imprimir el ticket, ofrecerlo o no imprimirlo, en todas las cajas de la sucursal. Llega a cada caja con
        // su copia (sin conexión) y con el ticket de cada cobro (en línea).
        api.MapPut("/ticket/al-cobrar", async (Guid cajaId, SolicitudAlCobrar s, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
        {
            var (caja, control) = await ExigirTicketAsync(db, cajaId, s.UsuarioId);
            var configuracion = await ParaCambiarAsync(db, caja.SucursalId, opciones.Value);
            if (configuracion.AlCobrar != s.AlCobrar)
            {
                configuracion.CambiarAlCobrar(s.AlCobrar);
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTicket,
                    $"Cambió qué se hace con el ticket al cobrar: «{ConfiguracionTicket.Nombre(s.AlCobrar)}»");
                await db.SaveChangesAsync();
            }
            return Dto(configuracion);
        });

        // «Imprimir lo que cobra el celular» (dueño, 2026-11-26; docs/celular-como-caja.md, paso 11): prendido, el ticket de lo que
        // cobra el celular sale solo en la impresora de la caja en cuyo turno entró. Por sucursal, como «Al cobrar».
        api.MapPut("/ticket/imprimir-lo-del-celular", async (Guid cajaId, SolicitudImprimirLoDelCelular s, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
        {
            var (caja, control) = await ExigirTicketAsync(db, cajaId, s.UsuarioId);
            var configuracion = await ParaCambiarAsync(db, caja.SucursalId, opciones.Value);
            if (configuracion.ImprimirLoDelCelular != s.Imprimir)
            {
                configuracion.CambiarImprimirLoDelCelular(s.Imprimir);
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTicket,
                    s.Imprimir ? "Prendió «Imprimir lo que cobra el celular»" : "Apagó «Imprimir lo que cobra el celular»");
                await db.SaveChangesAsync();
            }
            return Dto(configuracion);
        });

        // «Mandar los conteos a eleventa» (dueño, 2026-11-27; docs/propuestas/conteo-del-celular-a-eleventa.md, entrega 3): solo en el
        // piloto con eleventa. Prendido, y con el puente escribiendo, aceptar un conteo del celular le manda a eleventa cada diferencia
        // como ajuste de inventario. Apagado de fábrica. Verlo es libre; lo cambia quien entró con «Configuración de la tienda».
        api.MapGet("/mandar-conteos", async (Guid cajaId, PosDbContext db, OpcionesEleventa eleventa) =>
            await MandarConteosAsync(db, (await CajaAsync(db, cajaId)).SucursalId, eleventa));

        api.MapPut("/mandar-conteos", async (Guid cajaId, SolicitudMandarConteos s, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            var caja = await CajaAsync(db, cajaId);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            if (!eleventa.Activo)
                throw new InvalidOperationException("Esta tienda no convive con eleventa: no hay a dónde mandar los conteos.");
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == caja.SucursalId);
            if (configuracion is null)
            {
                configuracion = new ConfiguracionSucursal { SucursalId = caja.SucursalId };
                db.ConfiguracionesSucursal.Add(configuracion);
            }
            if (configuracion.MandarConteosAEleventa != s.Mandar)
            {
                configuracion.MandarConteosAEleventa = s.Mandar;
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    s.Mandar ? "Prendió «Mandar los conteos a eleventa»: al aceptar un conteo del celular, sus diferencias se le escriben a eleventa como ajustes"
                        : "Apagó «Mandar los conteos a eleventa»: los conteos del celular quedan por capturar a mano");
                await db.SaveChangesAsync();
            }
            return await MandarConteosAsync(db, caja.SucursalId, eleventa);
        });

        // «Recibir mercancía en el POS» (dueño, 2026-11-30; docs/propuestas/recibir-mercancia-con-eleventa.md, R2): solo en el piloto con eleventa.
        // Prendido, y con el puente escribiendo, las tres formas de recibir se abren aquí y lo recibido va a eleventa como su F4. Apagado de fábrica.
        // Es de la sucursal de esta instalación (nunca «alguna»): sin su identidad no se prende. Verlo es libre; lo cambia quien entró con
        // «Configuración de la tienda». Apagarlo con recepciones en la bandeja: esperan ahí hasta prenderlo otra vez o marcarlas a mano.
        api.MapGet("/recibir-en-el-pos", async (PosDbContext db, OpcionesEleventa eleventa) => await RecibirEnElPosAsync(db, eleventa));

        api.MapPut("/recibir-en-el-pos", async (Guid cajaId, SolicitudRecibirEnElPos s, PosDbContext db, OpcionesEleventa eleventa) =>
        {
            var caja = await CajaAsync(db, cajaId);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            if (!eleventa.Activo)
                throw new InvalidOperationException("Esta tienda no convive con eleventa: recibir ya se hace aquí.");
            var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db);
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursal);
            if (configuracion is null)
            {
                configuracion = new ConfiguracionSucursal { SucursalId = sucursal };
                db.ConfiguracionesSucursal.Add(configuracion);
            }
            if (configuracion.RecibirEnElPos != s.Recibir)
            {
                configuracion.RecibirEnElPos = s.Recibir;
                var sinMandar = await RecepcionesSinMandarAsync(db);
                control.Registrar(sucursal, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    s.Recibir ? "Prendió «Recibir mercancía en el POS»: se recibe aquí y va a eleventa como su F4; lo que se reciba aquí no se captura en eleventa"
                        : "Apagó «Recibir mercancía en el POS»: recibir vuelve a hacerse en eleventa"
                          + (sinMandar > 0 ? $"; quedan {sinMandar} {(sinMandar == 1 ? "recepción" : "recepciones")} sin mandar en la bandeja" : ""));
                await db.SaveChangesAsync();
            }
            return await RecibirEnElPosAsync(db, eleventa);
        });

        // «Quién manda en el catálogo» (central-catalogo-unico.md, decisión 2, pasos A1 y A4): solo en el piloto con eleventa y con la opción
        // de esta PC (Eleventa:CatalogoDesdeElPos, apagada de fábrica). Prendido, el catálogo se edita aquí, el puente lo escribe en eleventa y
        // la lectura ya no lo pisa. Apagado de fábrica. Verlo es libre; lo cambia quien entró con «Configuración de la tienda» (del dueño:
        // Puede/No). Prenderlo pide la opción de la PC, que esta caja le escriba a eleventa y que no falte nada de lo que falta para encender;
        // la pantalla antes enseña el ensayo en seco y pide confirmar la advertencia del dueño. Apagarlo con cambios del catálogo esperando
        // ir a eleventa pide confirmar que se pierden. Es de la sucursal de esta instalación.
        api.MapGet("/catalogo", async (Guid cajaId, PosDbContext db, OpcionesEleventa eleventa, RequisitosDelCatalogo requisitos) =>
            await QuienMandaAsync(db, await IdentidadDeLaInstalacion.SucursalAsync(db) ?? (await CajaAsync(db, cajaId)).SucursalId, eleventa, requisitos));

        // El ensayo en seco: lo que cambiaría en eleventa la primera vez, leído en vivo, sin escribir nada. Con el mismo permiso que prenderlo,
        // una lectura a la vez y sin cancelar a Firebird si la petición se corta (EnsayoEnVivo). Sin un ensayo leído, no se prende.
        api.MapGet("/catalogo/ensayo", async (Guid cajaId, Guid usuarioId, PosDbContext db, OpcionesEleventa eleventa, EnsayoEnVivo enVivo, CancellationToken ct) =>
        {
            var caja = await CajaAsync(db, cajaId);
            await new ServicioControl(db).ExigirDeLaSesionAsync(usuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            if (eleventa.Conexion() is not { } servidor)
                return new EnsayoDelCatalogoDto(0, 0, 0, 0, 0, [], "Esta tienda no lee eleventa.");
            try
            {
                var datos = await enVivo.LeerAsync(servidor, eleventa.EsperaMaxima, ct);
                var r = await CatalogoParaEleventa.EnsayoAsync(db, datos, ct: ct);
                enVivo.Leido();
                return new EnsayoDelCatalogoDto(r.Altas, r.Cambios, r.Bajas, r.PorRevisar, r.DepartamentosNuevos, r.Ejemplos, DepartamentosBorrados: r.DepartamentosBorrados,
                    DepartamentosRenombrados: r.DepartamentosRenombrados);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return new EnsayoDelCatalogoDto(0, 0, 0, 0, 0, [], PapeleriaPos.Eleventa.LectorEleventa.Explicar(ex, servidor));
            }
        });

        api.MapPut("/catalogo", async (Guid cajaId, SolicitudQuienMandaEnElCatalogo s, PosDbContext db, OpcionesEleventa eleventa, RequisitosDelCatalogo requisitos,
            EnsayoEnVivo enVivo, EnvioVentasEleventa envios) =>
        {
            var caja = await CajaAsync(db, cajaId);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            if (!eleventa.Activo)
                throw new InvalidOperationException("Esta tienda no lee eleventa: el catálogo ya es de aquí.");
            // El de la sucursal de esta instalación, que es la de su eleventa.
            var sucursalId = await IdentidadDeLaInstalacion.SucursalAsync(db) ?? caja.SucursalId;
            var configuracion = await db.ConfiguracionesSucursal.SingleOrDefaultAsync(c => c.SucursalId == sucursalId);
            if (configuracion is null)
            {
                configuracion = new ConfiguracionSucursal { SucursalId = sucursalId };
                db.ConfiguracionesSucursal.Add(configuracion);
            }
            if (configuracion.ElPosMandaEnElCatalogo != s.ElPosManda)
            {
                if (s.ElPosManda && !eleventa.CatalogoDesdeElPos)
                    throw new InvalidOperationException("Esta PC no tiene prendida la opción del catálogo desde el POS (Eleventa:CatalogoDesdeElPos).");
                if (s.ElPosManda && !eleventa.Escribir)
                    throw new InvalidOperationException("Esta caja no le escribe a eleventa: lo que se cambie aquí no llegaría allá. Prende el puente antes.");
                // La guarda (revisiones del #267 y #275): no se prende mientras falte algo de lo que el puente necesita para mandar en el catálogo.
                if (s.ElPosManda && requisitos.Faltan.Count > 0)
                    throw new InvalidOperationException($"Todavía no se puede: {string.Join(" ", requisitos.Faltan)}");
                // Sin haber visto qué cambiaría en eleventa (el ensayo en seco leyó eleventa hace poco), no se prende.
                if (s.ElPosManda && !enVivo.Reciente())
                    throw new InvalidOperationException($"Antes de prenderlo hay que ver qué cambiaría en eleventa (un ensayo en seco que haya leído eleventa en los "
                        + $"últimos {EnsayoEnVivo.Vigencia.TotalMinutes:0} minutos): vuelve a elegirlo para leerlo.");
                // Al apagar, con la bandeja quieta: que una vuelta no ponga algo del catálogo (ni la marca de encender) justo después de soltarlo.
                using var candado = s.ElPosManda ? null
                    : await envios.IntentarCandadoAsync(EnvioVentasEleventa.EsperaDesdeLaPantalla) ?? throw new InvalidOperationException(EnvioVentasEleventa.BandejaMandando);
                var sinMandar = s.ElPosManda ? new CatalogoSinMandar(0, 0) : await CatalogoParaEleventa.PendientesAsync(db);
                // Confirmado con lo que se veía: si mientras tanto creció lo que se pierde, se pregunta otra vez con lo de ahora. Si bajó (algo
                // llegó a eleventa), no: en la primera pasada cambia en cada vuelta, y el freno no debe pedir varios Enter.
                var visto = s.CambiosVistos is { } cambiosVistos && (sinMandar.Cambios > cambiosVistos || sinMandar.Nuevos > (s.NuevosVistos ?? 0));
                if (sinMandar.Total > 0 && (!s.AunqueSePierdan || visto))
                    throw new InvalidOperationException($"{AdvertenciaDelCatalogo.AlApagar(sinMandar.Cambios, sinMandar.Nuevos)} {AdvertenciaDelCatalogo.Confirmalo}");
                configuracion.ElPosMandaEnElCatalogo = s.ElPosManda;
                // Al apagarlo, lo del catálogo que esperaba en la bandeja ya no se manda, y las marcas se reinician: si se vuelve a prender,
                // eleventa pudo cambiar mientras tanto y se le pone todo lo de aquí otra vez (CatalogoParaEleventa.EncolarAsync, la primera vez).
                if (!s.ElPosManda)
                    await CatalogoParaEleventa.SoltarAsync(db);
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    s.ElPosManda ? $"Prendió «El POS manda en el catálogo», con la advertencia: {AdvertenciaDelCatalogo.Texto}"
                        : "Apagó «El POS manda en el catálogo»: los productos se vuelven a editar en eleventa"
                          + (sinMandar.Total > 0 ? $"; {AdvertenciaDelCatalogo.AlApagar(sinMandar.Cambios, sinMandar.Nuevos)}" : ""));
                await db.SaveChangesAsync();
            }
            return await QuienMandaAsync(db, sucursalId, eleventa, requisitos);
        });

        // Cómo sale el ticket (2026-11-21): la letra, los nombres con mayúsculas, qué renglones lleva. Completo, como lo arma la
        // pantalla sobre lo de ahora; a la bitácora, solo lo que cambió.
        api.MapPut("/ticket/formato", async (Guid cajaId, SolicitudFormatoTicket s, PosDbContext db, IOptions<OpcionesTicket> opciones) =>
        {
            var (caja, control) = await ExigirTicketAsync(db, cajaId, s.UsuarioId);
            var configuracion = await ParaCambiarAsync(db, caja.SucursalId, opciones.Value);
            var antes = configuracion.Formato;
            configuracion.CambiarFormato(s.Formato ?? throw new ArgumentException("Falta cómo sale el ticket."));
            if (configuracion.Formato.Cambios(antes) is { Count: > 0 } cambios)
            {
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTicket, $"Cambió cómo sale el ticket: {string.Join(", ", cambios)}");
                await db.SaveChangesAsync();
            }
            return Dto(configuracion);
        });

        // Respaldos (2026-10-22): con «Configuración de la tienda». Ver dónde se guardan, el último, cómo va «Respaldar ahora», que
        // usa el mismo ServicioRespaldos de la copia diaria y la del corte Z, y la restauración pedida o la de este arranque.
        api.MapGet("/respaldos", async (Guid cajaId, Guid usuarioId, PosDbContext db, ServicioRespaldos respaldos, RestauracionDeRespaldos restauracion) =>
        {
            var caja = await CajaAsync(db, cajaId);
            await new ServicioControl(db).ExigirParaVerAsync(usuarioId, caja.SucursalId, AccionControlada.ConfigurarTienda);
            return EstadoDeRespaldos(respaldos, restauracion);
        });

        // «Respaldar ahora»: empieza la copia en segundo plano y contesta enseguida; la pantalla pregunta cómo va (revisión del PR
        // #133). Si ya hay una en camino, no empieza otra. Al terminar queda en la bitácora, bien o mal.
        api.MapPost("/respaldos", async (Guid cajaId, SolicitudRespaldo s, PosDbContext db, ServicioRespaldos respaldos, RestauracionDeRespaldos restauracion,
            IServiceScopeFactory alcances) =>
        {
            var caja = await CajaAsync(db, cajaId);
            await new ServicioControl(db).ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            respaldos.IniciarAhora(async terminado =>
            {
                await using var alcance = alcances.CreateAsyncScope();
                var otra = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
                new ServicioControl(otra).Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    terminado.Hecho is { } hecho ? $"Respaldó la base: {Path.GetFileName(hecho.Ruta)} ({hecho.Tamano})" : $"Pidió respaldar la base: {terminado.Fallo}");
                await otra.SaveChangesAsync();
            });
            return EstadoDeRespaldos(respaldos, restauracion);
        });

        // Restaurar un respaldo (2026-10-23): la lista, con el de antes del apagón señalado si la base no pasó la revisión al arrancar.
        api.MapGet("/respaldos/lista", async (Guid cajaId, Guid usuarioId, PosDbContext db, RestauracionDeRespaldos restauracion, RevisionAlArrancar revision,
            IReinicioDelServicio reinicio, OpcionesEleventa eleventa) =>
        {
            var caja = await CajaAsync(db, cajaId);
            await new ServicioControl(db).ExigirParaVerAsync(usuarioId, caja.SucursalId, AccionControlada.ConfigurarTienda);
            return new RestaurablesDto(restauracion.Listar(revision.BaseDanada ? revision.Respaldo : null), reinicio.Automatico, eleventa.Escribir);
        });

        // Quien tiene «Configuración de la tienda» y vuelve a escribir su PIN: deja el pedido y, si es servicio de Windows, en cuanto
        // sale la respuesta el servicio se detiene y Windows lo vuelve a arrancar ya con el respaldo (RestauracionDeRespaldos). En la
        // caja del navegador se restaura la próxima vez que se arranque.
        api.MapPost("/respaldos/restaurar", async (Guid cajaId, SolicitudRestaurar s, PosDbContext db, ServicioRespaldos respaldos,
            RestauracionDeRespaldos restauracion, IReinicioDelServicio reinicio, HttpContext http, ILoggerFactory registros) =>
        {
            var caja = await CajaAsync(db, cajaId);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            await control.ConfirmarPinAsync(s.UsuarioId, s.Pin, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda, $"restaurar el respaldo {s.Archivo}");
            if (respaldos.EstadoAhora is { Haciendo: true })
                throw new InvalidOperationException("Se está haciendo un respaldo («Respaldar ahora»): restaura cuando termine.");
            // Dejar el pedido es lo último que puede fallar (revisión del PR #136): con algo después que todavía fallara, la pantalla
            // diría que no se pudo, el servicio no se reiniciaría y el respaldo se restauraría la próxima vez que arrancara, días después.
            var pedida = restauracion.Pedir(s.Archivo, s.UsuarioId, caja.Id, caja.SucursalId, reinicio.Automatico);
            // Después de que la respuesta salió: la caja que lo pidió sabe que se pidió antes de que el servicio se detenga.
            if (reinicio.Automatico)
                http.Response.OnCompleted(() =>
                {
                    reinicio.Reiniciar();
                    return Task.CompletedTask;
                });
            try
            {
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda,
                    $"Pidió restaurar {pedida.Descripcion}: " + (reinicio.Automatico ? "la caja principal se reinicia" : "se restaura al volver a arrancar la caja principal"));
                await db.SaveChangesAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // La base que se va a reemplazar puede ser la dañada: el pedido ya está; la base restaurada lo anota al arrancar.
                registros.CreateLogger("Restaurar").LogWarning(ex, "No se pudo anotar en la bitácora el pedido de restaurar {Archivo}.", s.Archivo);
            }
            return EstadoDeRespaldos(respaldos, restauracion);
        });

        // Sin el reinicio automático (la caja del navegador): quitar el pedido mientras la caja principal no vuelve a arrancar.
        api.MapPost("/respaldos/restaurar/cancelar", async (Guid cajaId, SolicitudRespaldo s, PosDbContext db, ServicioRespaldos respaldos,
            RestauracionDeRespaldos restauracion) =>
        {
            var caja = await CajaAsync(db, cajaId);
            var control = new ServicioControl(db);
            await control.ExigirDeLaSesionAsync(s.UsuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTienda);
            if (restauracion.Cancelar() is { } cancelada)
            {
                control.Registrar(caja.SucursalId, caja.Id, s.UsuarioId, AccionControlada.ConfigurarTienda, $"Ya no se restaura {cancelada.Descripcion}");
                await db.SaveChangesAsync();
            }
            return EstadoDeRespaldos(respaldos, restauracion);
        });
    }

    private static RespaldosDto EstadoDeRespaldos(ServicioRespaldos respaldos, RestauracionDeRespaldos restauracion) =>
        new(respaldos.Carpeta, respaldos.Dias, respaldos.Ultimo(), respaldos.NoSeHacenPorque, respaldos.EstadoAhora, restauracion.Ultima, respaldos.Fallo,
            respaldos.Guardan);

    private static async Task<MandarConteosDto> MandarConteosAsync(PosDbContext db, Guid sucursalId, OpcionesEleventa eleventa) =>
        new(eleventa.Activo,
            await db.ConfiguracionesSucursal.AsNoTracking().Where(c => c.SucursalId == sucursalId).Select(c => c.MandarConteosAEleventa).FirstOrDefaultAsync(),
            eleventa.Escribir);

    private static async Task<RecibirEnElPosDto> RecibirEnElPosAsync(PosDbContext db, OpcionesEleventa eleventa) =>
        await IdentidadDeLaInstalacion.SucursalAsync(db) is { } sucursal
            ? new(eleventa.Activo,
                await db.ConfiguracionesSucursal.AsNoTracking().Where(c => c.SucursalId == sucursal).Select(c => c.RecibirEnElPos).FirstOrDefaultAsync(),
                eleventa.Escribir, null, await RecepcionesSinMandarAsync(db))
            : new(eleventa.Activo, false, eleventa.Escribir, IdentidadDeLaInstalacion.SinSucursal);

    private static Task<int> RecepcionesSinMandarAsync(PosDbContext db) =>
        db.EnviosAEleventa.CountAsync(e => e.Tipo == TipoEnvioEleventa.Recepcion && e.Estado == EstadoEnvioEleventa.Pendiente);

    private static async Task<QuienMandaEnElCatalogoDto> QuienMandaAsync(PosDbContext db, Guid sucursalId, OpcionesEleventa eleventa, RequisitosDelCatalogo requisitos)
    {
        var elPosManda = await TrastiendaEnElPiloto.ElPosMandaAsync(db, sucursalId);
        var sinMandar = elPosManda ? await CatalogoParaEleventa.PendientesAsync(db) : new CatalogoSinMandar(0, 0);
        return new(eleventa.Activo, elPosManda, eleventa.Escribir, eleventa.CatalogoDesdeElPos, requisitos.Faltan, sinMandar.Cambios, sinMandar.Nuevos);
    }

    private static async Task<Caja> CajaAsync(PosDbContext db, Guid cajaId) =>
        await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId) ?? throw new InvalidOperationException("La caja no existe.");

    /// <summary>La de la sucursal o, si nunca se ha guardado, los textos de appsettings.</summary>
    public static async Task<ConfiguracionTicket> ConfiguracionAsync(PosDbContext db, Guid sucursalId, OpcionesTicket opciones)
    {
        if (await db.ConfiguracionesTicket.AsNoTracking().SingleOrDefaultAsync(c => c.SucursalId == sucursalId) is { } guardada)
            return guardada;
        var predeterminada = new ConfiguracionTicket { SucursalId = sucursalId };
        predeterminada.CambiarTextos(opciones.Encabezado, opciones.Pie);
        return predeterminada;
    }

    public static LogoTicketDto? Logo(ConfiguracionTicket c) =>
        c.LogoBits is { } bits ? new LogoTicketDto(c.LogoAncho!.Value, c.LogoAlto!.Value, Convert.ToBase64String(bits)) : null;

    private static ConfiguracionTicketDto Dto(ConfiguracionTicket c) =>
        Logo(c) is { } logo
            ? new ConfiguracionTicketDto(c.RenglonesEncabezado, c.RenglonesPie, logo, Convert.ToBase64String(LogoTicket.ComoPng(logo)), c.AlCobrar, c.Formato,
                c.ImprimirLoDelCelular)
            : new ConfiguracionTicketDto(c.RenglonesEncabezado, c.RenglonesPie, null, null, c.AlCobrar, c.Formato, c.ImprimirLoDelCelular);

    /// <summary>Quien entró a la caja, con «Configurar el ticket» en «Puede»: si no, el error dice quién lo tiene.</summary>
    private static async Task<(Caja Caja, ServicioControl Control)> ExigirTicketAsync(PosDbContext db, Guid cajaId, Guid usuarioId)
    {
        var caja = await db.Cajas.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cajaId) ?? throw new InvalidOperationException("La caja no existe.");
        var control = new ServicioControl(db);
        await control.ExigirDeLaSesionAsync(usuarioId, caja.SucursalId, caja.Id, AccionControlada.ConfigurarTicket);
        return (caja, control);
    }

    private static async Task<ConfiguracionTicket> ParaCambiarAsync(PosDbContext db, Guid sucursalId, OpcionesTicket opciones)
    {
        if (!await db.Sucursales.AnyAsync(s => s.Id == sucursalId))
            throw new InvalidOperationException("La sucursal no existe.");
        if (await db.ConfiguracionesTicket.SingleOrDefaultAsync(c => c.SucursalId == sucursalId) is { } guardada)
            return guardada;
        var nueva = await ConfiguracionAsync(db, sucursalId, opciones);
        db.ConfiguracionesTicket.Add(nueva);
        return nueva;
    }
}
