using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Servicio;

/// <summary>
/// La transición a la red cifrada, del lado del servicio (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 6). Al arrancar
/// decide si empieza (había llaves de la forma de antes y la misma <c>pos.llave</c>), si no hay (una PC nueva, o una tienda sin llaves de
/// antes) o si ya se cerró. Cada rato revisa el plazo de 7 días y, desde el día 3, pone en el «!» el nombre de cada equipo que todavía
/// habla sin cifrar. Al cerrar le quita el equipo a las cajas que siguen con una llave de antes, como «Quitar el equipo», salvo a la
/// principal de esta instalación, que la estrena en cuanto abre su ventana; así, aunque se perdiera <c>pos.transicion</c>, no vuelve a
/// empezar. Cerrada, al siguiente arranque el 5080 solo escucha en esta misma PC (<see cref="PuertoCifrado"/>).
/// </summary>
public sealed class CierreDeLaRed(IServiceScopeFactory alcances, TransicionDeLaRed transicion, Lazy<LlaveDelServicio> llave, RevisionAlArrancar revision,
    LlavesDeCajas llaves, IConfiguration configuracion, TimeProvider reloj, ILogger<CierreDeLaRed> log) : BackgroundService
{
    /// <summary>Cada cuánto se revisa el plazo y los avisos.</summary>
    public static readonly TimeSpan Cada = TimeSpan.FromMinutes(30);

    /// <summary>La clave del aviso de un equipo que todavía habla sin cifrar (uno por caja).</summary>
    public static string ClaveDelAviso(Guid cajaId) => $"{PrefijoDelAviso}{cajaId:N}";

    public const string PrefijoDelAviso = "sin-cifrar:";

    /// <summary>
    /// El ajuste que la apaga: las pruebas, para que no compita con las que preparan llaves de antes (las de la transición la llaman
    /// directo).
    /// </summary>
    public const string Ajuste = "Red:Transicion:Activa";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        if (revision.BaseDanada || !configuracion.GetValue(Ajuste, true))
            return;
        try
        {
            await AlArrancarAsync(ct);
            using var periodo = new PeriodicTimer(Cada, reloj);
            while (await periodo.WaitForNextTickAsync(ct))
                await RevisarConCuidadoAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Se detuvo el servicio.
        }
    }

    private async Task RevisarConCuidadoAsync(CancellationToken ct)
    {
        try
        {
            await RevisarAsync(ct);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            // Nunca detiene al servicio: lo intenta en la siguiente vuelta.
            log.LogWarning(ex, "No se pudo revisar la transición a la red cifrada.");
        }
    }

    /// <summary>Lo de al arrancar: empezar, no tener transición, o (cerrada) quitar el equipo a las llaves de antes de un respaldo viejo.</summary>
    public async Task AlArrancarAsync(CancellationToken ct = default)
    {
        try
        {
            await using var alcance = alcances.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var ahora = reloj.GetUtcNow().UtcDateTime;
            var deAntes = await DeAntesAsync(db, ct);
            switch (transicion.EtapaA(ahora))
            {
                case TransicionDeLaRed.Etapa.SinEmpezar when deAntes.Count > 0 && !llave.Value.Nueva:
                    transicion.Empezar(ahora);
                    log.LogInformation("Empieza la transición a la red cifrada: {Equipos} equipos todavía hablan sin cifrar; el HTTP de la red se cierra el {Cierre:yyyy-MM-dd}.",
                        deAntes.Count, ahora + TransicionDeLaRed.Plazo);
                    break;
                case TransicionDeLaRed.Etapa.SinEmpezar when deAntes.Count > 0:
                    // Una PC nueva (su pos.llave también): las cajas se dan de alta otra vez de todos modos.
                    await CerrarAsync(db, conLaPrincipal: true, "esta caja principal tiene una llave nueva", null, ct);
                    break;
                case TransicionDeLaRed.Etapa.SinEmpezar:
                    // Nadie habla sin cifrar (una tienda nueva, o la base vacía de una PC recién instalada): no hay nada que esperar.
                    transicion.Cerrar(ahora, sinTransicion: true);
                    break;
                case TransicionDeLaRed.Etapa.Cerrada when transicion.CerradaSinTransicion && deAntes.Count > 0 && !llave.Value.Nueva:
                    // Se cerró sin transición y después llegó una base con llaves de antes (la mudanza de la base de otra PC, que el
                    // instalador ya apuntó a esta, o un respaldo de antes del cambio): empieza aquí, como si se actualizara en esta PC.
                    transicion.Reabrir(ahora);
                    log.LogInformation("Empieza la transición a la red cifrada con la base que llegó: {Equipos} equipos todavía hablan sin cifrar; el HTTP de la red se cierra el {Cierre:yyyy-MM-dd}.",
                        deAntes.Count, ahora + TransicionDeLaRed.Plazo);
                    break;
                case TransicionDeLaRed.Etapa.Cerrada when transicion.CerradaUtc is not null && deAntes.Count > 0:
                    // Un respaldo de antes del cambio trajo llaves de antes: no sirven, a ninguna (tampoco a la principal, cuya caja.json ya tiene la nueva).
                    await CerrarAsync(db, conLaPrincipal: true, "venían en un respaldo de antes de la red cifrada", null, ct);
                    break;
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            log.LogWarning(ex, "No se pudo revisar al arrancar la transición a la red cifrada.");
        }
        await RevisarConCuidadoAsync(ct);
    }

    /// <summary>El plazo de 7 días (cierra) y, desde el día 3, el aviso de cada equipo que falta.</summary>
    public async Task RevisarAsync(CancellationToken ct = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        await using var alcance = alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        var etapa = transicion.EtapaA(ahora);
        if (etapa == TransicionDeLaRed.Etapa.Cerrada && transicion.CerradaUtc is null)
        {
            await CerrarAsync(db, conLaPrincipal: false, "pasaron 7 días desde que se actualizó la caja principal", null, ct);
            return;
        }
        if (etapa != TransicionDeLaRed.Etapa.Abierta || transicion.InicioUtc is not { } inicio || ahora - inicio < TransicionDeLaRed.AvisarDesde)
            return;
        var deAntes = await DeAntesAsync(db, ct);
        var avisos = new RegistroAvisos(db);
        foreach (var porSucursal in deAntes.GroupBy(c => c.SucursalId))
        {
            foreach (var caja in porSucursal)
            {
                var equipo = caja.Equipo ?? caja.Nombre;
                await avisos.PonerAsync(new AvisoNuevo(caja.SucursalId, ModulosDeAvisos.Red.Clave, ClaveDelAviso(caja.Id), NivelAviso.Urgente,
                    $"«{equipo}» ({caja.Nombre}) todavía habla sin cifrar",
                    $"Actualízalo antes del {HoraMexico.ALocal(transicion.SeCierraUtc ?? ahora):dd/MM}: ese día se cierra el HTTP de la red y, si no, se le quita "
                    + "el equipo. Si ya no se usa, quítale el equipo en Configuración › Cajas. Si ya está actualizado, no está entrando por el "
                    + $"puerto cifrado ({PuertoCifrado.PuertoPorOmision}): vuelve a correr la actualización en la caja principal, que lo abre."), ct);
            }
            await avisos.QuitarAsync(porSucursal.Key, ModulosDeAvisos.Red.Clave, PrefijoDelAviso,
                [.. porSucursal.Select(c => ClaveDelAviso(c.Id))], ct);
        }
        foreach (var sucursal in await db.Sucursales.Select(s => s.Id).ToListAsync(ct))
            if (deAntes.All(c => c.SucursalId != sucursal))
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Red.Clave, PrefijoDelAviso, ct: ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Cierra el HTTP de la red: a las cajas que siguen con una llave de antes se les quita el equipo (con <paramref name="conLaPrincipal"/>,
    /// también a la principal), queda en la bitácora con el porqué y se anota cerrada. Dice a cuántas se les quitó.
    /// </summary>
    /// <param name="quien">Quien lo cerró desde Configuración; vacío si fue el plazo o el arranque.</param>
    public async Task<int> CerrarAsync(PosDbContext db, bool conLaPrincipal, string porque, Guid? quien, CancellationToken ct = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var quitadas = (await DeAntesAsync(db, ct)).Where(c => conLaPrincipal || !c.EsPrincipal).ToList();
        var control = new ServicioControl(db);
        foreach (var caja in quitadas)
        {
            control.Registrar(caja.SucursalId, caja.Id, quien, AccionControlada.AdministrarCajas,
                $"Se quitó el equipo «{caja.Equipo ?? caja.Nombre}» de {caja.Nombre}: su llave era de antes de la red cifrada ({porque})");
            caja.QuitarEquipo();
        }
        foreach (var sucursal in await db.Sucursales.Select(s => s.Id).ToListAsync(ct))
            await new RegistroAvisos(db).QuitarAsync(sucursal, ModulosDeAvisos.Red.Clave, PrefijoDelAviso, ct: ct);
        await db.SaveChangesAsync(ct);
        llaves.Olvidar();
        transicion.Cerrar(ahora);
        log.LogInformation("Se cerró el HTTP de la red ({Porque}); se quitó el equipo a {Cajas} cajas con la llave de antes.", porque, quitadas.Count);
        return quitadas.Count;
    }

    /// <summary>Las cajas activas cuyo equipo tiene una llave de la forma de antes.</summary>
    public static async Task<List<Caja>> DeAntesAsync(PosDbContext db, CancellationToken ct = default) =>
        (await db.Cajas.Where(c => c.Activa && c.LlaveHuella != null).ToListAsync(ct)).Where(c => LlaveCaja.EsDeAntes(c.LlaveHuella!)).ToList();
}
