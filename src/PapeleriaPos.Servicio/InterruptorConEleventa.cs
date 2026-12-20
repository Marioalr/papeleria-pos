using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Eleventa;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Servicio;

/// <summary>
/// El «Interruptor con eleventa» de la sucursal (terminar el puente, docs/propuestas/puente-terminacion.md, sección 6; PR 3): reemplaza a «El
/// POS manda en el catálogo» y a «Recibir mercancía en el POS». Vive en la memoria de este servicio, el de la caja principal, con tres
/// estados (<see cref="EstadoDelInterruptor"/>):
/// <list type="bullet">
/// <item><b>Prendido:</b> lo prende quien tiene el permiso de la pantalla donde está (respuesta 4 del dueño), después de leer eleventa; si
/// eleventa no contesta, se prende con aviso (M7). Se apaga solo 5 minutos después de que ninguna caja está en sus pantallas, o tras 15
/// minutos sin guardar nada en ellas (por revisar); o a mano.</item>
/// <item><b>Terminando de mandar:</b> ya se apagó, pero falta que llegue a eleventa algo de lo que lo sostiene (N2, con lo que angostó la
/// revisora el 2026-12-11): los cambios pendientes de lo que eleventa ya tiene, salvo una baja que espera a que una caja de eleventa cobre;
/// las recepciones pendientes, y las altas que esas recepciones esperan. Un alta sola no lo sostiene, nazca cuando nazca. No se edita, y la
/// lectura no pisa. En cuanto no queda nada, se apaga.</item>
/// <item><b>Apagado:</b> eleventa manda.</item>
/// </list>
/// <para>
/// Al arrancar, el estado sale de la bandeja (G2 b): con algo de lo que sostiene «Terminando de mandar», es ese. El «!» de Ventas no se
/// guarda: se calcula al pedirlo (<see cref="Aviso"/>), así siempre dice la hora que este servicio de verdad aplicará, también después de un
/// reinicio (G2 d; respuesta 5 de la revisora). Cada cambio de estado deja su renglón en la bitácora, que viaja al central, con la sucursal y
/// la caja donde se prendió (respuesta 9): el panel del central rearma los tres estados con ellos (<see cref="Renglon"/>).
/// </para>
/// <para>
/// Quién está en sus pantallas: cada una manda un latido cada 30 segundos mientras está abierta y avisa al cerrarse o dejarse; los 5 minutos
/// cuentan desde esa salida. Una caja que desapareció sin avisar deja de contar 70 segundos después de su último latido (respuesta 5).
/// </para>
/// Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public sealed class InterruptorConEleventa(IServiceScopeFactory alcances, OpcionesEleventa opciones, RequisitosDelCatalogo requisitos,
    ILecturaParaPrender lectura, TimeProvider reloj, ILogger<InterruptorConEleventa> log) : BackgroundService, IInterruptorConEleventa
{
    /// <summary>Se apaga solo este tiempo después de que ninguna caja está en sus pantallas (por revisar).</summary>
    public static readonly TimeSpan FueraDeSusPantallas = TimeSpan.FromMinutes(5);

    /// <summary>Se apaga solo tras este tiempo sin guardar nada en sus pantallas (por revisar).</summary>
    public static readonly TimeSpan SinGuardar = TimeSpan.FromMinutes(15);

    /// <summary>Cada cuánto manda su latido una pantalla abierta.</summary>
    public static readonly TimeSpan CadaLatido = TimeSpan.FromSeconds(30);

    /// <summary>Una caja que dejó de latir sin avisar deja de contar este tiempo después de su último latido.</summary>
    public static readonly TimeSpan CajaQueDesaparecio = TimeSpan.FromSeconds(70);

    /// <summary>Cada cuánto revisa si ya se venció o si ya terminó de mandar.</summary>
    public static readonly TimeSpan CadaRevision = TimeSpan.FromSeconds(5);

    /// <summary>Con lo que empieza su renglón en la bitácora: «Interruptor con eleventa · prendido · …».</summary>
    public const string Renglon = TextosDelInterruptor.Nombre;

    private readonly Lock _candado = new();
    private EstadoDelInterruptor _estado = EstadoDelInterruptor.Apagado;
    private Encendido? _encendido;
    private DateTime _ultimoGuardadoUtc;
    private Apagado? _apagado;
    private (int Faltan, string? Tardan) _terminando;
    private readonly Dictionary<(Guid Caja, PantallaDelInterruptor Pantalla), Presencia> _presencias = [];
    private DateTime _ultimaSalidaUtc;
    private Guid? _sucursal;
    private volatile bool _arrancado;

    private sealed record Encendido(DateTime DesdeUtc, Guid UsuarioId, string Quien, Guid CajaId, Guid SucursalId, PantallaDelInterruptor Pantalla, bool SinLeer);

    private sealed record Apagado(DateTime Utc, MotivoDeApagado Motivo, string? Quien, Guid? CajaId, AccionControlada Accion);

    private sealed record Presencia(string Caja, DateTime UltimoUtc);

    private DateTime Ahora => reloj.GetUtcNow().UtcDateTime;

    public EstadoDelInterruptor Estado
    {
        get
        {
            lock (_candado)
                return _estado;
        }
    }

    public bool DaDeAlta => opciones.Escribir && opciones.CatalogoDesdeElPos && requisitos.Faltan.Count == 0;

    /// <summary>
    /// Por qué esta caja principal no lo puede prender, sin preguntarle nada a la base: vacío si puede. Los mismos requisitos que pedía «El POS
    /// manda en el catálogo»: el puente escribiendo, la opción de la PC y nada pendiente para encender.
    /// </summary>
    public string? NoSePrende() =>
        !opciones.Activo ? "Esta tienda no lee eleventa."
        : !opciones.Escribir ? "Esta caja no le escribe a eleventa: lo que se haga aquí no llegaría allá. Prende el puente antes."
        : !opciones.CatalogoDesdeElPos ? "Esta PC no tiene prendida la opción del catálogo desde el POS (Eleventa:CatalogoDesdeElPos)."
        : requisitos.Faltan.Count > 0 ? $"Todavía no se puede: {string.Join(" ", requisitos.Faltan)}"
        : null;

    public string NoSeGuardo()
    {
        lock (_candado)
            return TextosDelInterruptor.NoSeGuardo(ApagadoDto(_apagado), _estado);
    }

    public void Guardo()
    {
        lock (_candado)
            if (_estado == EstadoDelInterruptor.Prendido)
                _ultimoGuardadoUtc = Ahora;
    }

    /// <summary>Para las pruebas: lo apaga sin su renglón en la bitácora ni «terminando de mandar» (<see cref="PrenderParaPruebas"/> lo prende).</summary>
    internal void ApagarParaPruebas()
    {
        lock (_candado)
            (_estado, _encendido) = (EstadoDelInterruptor.Apagado, null);
    }

    /// <summary>
    /// Para las pruebas: lo prende como si alguien lo hubiera prendido en esa pantalla, sin leer eleventa, sin permisos y sin su renglón en la
    /// bitácora (<see cref="ApagarParaPruebas"/> lo apaga). Lo que prueba prenderlo de verdad va por la API, con una lectura de mentiras
    /// (<see cref="ILecturaParaPrender"/>).
    /// </summary>
    internal void PrenderParaPruebas(Guid sucursalId, Guid cajaId, PantallaDelInterruptor pantalla = PantallaDelInterruptor.Productos, string quien = "Prueba")
    {
        lock (_candado)
        {
            var ahora = Ahora;
            (_estado, _encendido, _ultimoGuardadoUtc, _sucursal) =
                (EstadoDelInterruptor.Prendido, new Encendido(ahora, Guid.Empty, quien, cajaId, sucursalId, pantalla, false), ahora, sucursalId);
        }
    }

    // ── Cómo está ─────────────────────────────────────────────────────────────

    /// <summary>Cómo está, para la franja, las tarjetas y Configuración.</summary>
    public InterruptorDto Foto()
    {
        if (!opciones.Activo)
            return InterruptorDto.FueraDelPiloto;
        lock (_candado)
        {
            var ahora = Ahora;
            var enUso = EnUso(ahora);
            return _estado switch
            {
                EstadoDelInterruptor.Prendido when _encendido is { } e => new InterruptorDto(true, _estado, NoSePrende(), HoraMexico.ALocal(e.DesdeUtc),
                    e.Quien, HoraMexico.ALocal(SeApagaUtc(ahora)!.Value), e.SinLeer, 0, null, ApagadoDto(_apagado), enUso),
                EstadoDelInterruptor.TerminandoDeMandar => new InterruptorDto(true, _estado, NoSePrende(), null, null, null, false, _terminando.Faltan,
                    _terminando.Tardan, ApagadoDto(_apagado), enUso),
                _ => new InterruptorDto(true, EstadoDelInterruptor.Apagado, NoSePrende(), null, null, null, false, 0, null, ApagadoDto(_apagado), enUso),
            };
        }
    }

    /// <summary>
    /// El «!» de Ventas de la sucursal, mientras está prendido o terminando de mandar (sección 6; maquetas 8a y 8b): en todas las cajas del POS.
    /// No se guarda: se calcula al pedirlo, con la hora que este servicio aplicará. Vacío si está apagado o es de otra sucursal.
    /// </summary>
    public AvisoDto? Aviso(Guid sucursalId)
    {
        var foto = Foto();
        DateTime desdeUtc;
        Guid? suya;
        lock (_candado)
            (desdeUtc, suya) = (_encendido?.DesdeUtc ?? _apagado?.Utc ?? Ahora, _sucursal);
        if (TextosDelInterruptor.TextoDelAviso(foto) is not { } texto || suya is { } deEsta && deEsta != sucursalId)
            return null;
        return new AvisoDto(IdDelAviso(sucursalId), ModulosDeAvisos.Eleventa.Clave, ModulosDeAvisos.Eleventa.Nombre, ModulosDeAvisos.Eleventa.Icono,
            ClaveDelAviso, NivelAviso.Atencion, TextosDelInterruptor.TituloDelAviso, texto, null, null, null, HoraMexico.ALocal(desdeUtc));
    }

    /// <summary>La clave de su «!» en el módulo del piloto con eleventa.</summary>
    public const string ClaveDelAviso = "interruptor";

    private static Guid IdDelAviso(Guid sucursalId) =>
        new(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{sucursalId:N}:{ModulosDeAvisos.Eleventa.Clave}:{ClaveDelAviso}"))
            .AsSpan(0, 16));

    // ── Quién está en sus pantallas ──────────────────────────────────────────

    /// <summary>
    /// El latido de una de sus pantallas, o su salida (<paramref name="salir"/>): al cerrarse o dejarse, los 5 minutos cuentan desde ahí.
    /// Regresa cómo está, para que la pantalla vea si cambió.
    /// </summary>
    public InterruptorDto Latir(Guid cajaId, string caja, PantallaDelInterruptor pantalla, bool salir)
    {
        lock (_candado)
        {
            var ahora = Ahora;
            if (salir)
            {
                if (_presencias.Remove((cajaId, pantalla)))
                    _ultimaSalidaUtc = Max(_ultimaSalidaUtc, ahora);
            }
            else
                _presencias[(cajaId, pantalla)] = new Presencia(caja, ahora);
        }
        return Foto();
    }

    /// <summary>Las cajas que están en sus pantallas; quita las que desaparecieron (cuentan hasta 70 segundos después de su último latido).</summary>
    private List<UsoDelInterruptorDto> EnUso(DateTime ahora)
    {
        foreach (var (clave, presencia) in _presencias.ToList())
            if (presencia.UltimoUtc + CajaQueDesaparecio <= ahora)
            {
                _presencias.Remove(clave);
                _ultimaSalidaUtc = Max(_ultimaSalidaUtc, presencia.UltimoUtc + CajaQueDesaparecio);
            }
        return _presencias.OrderBy(p => p.Value.Caja, StringComparer.Ordinal).ThenBy(p => p.Key.Pantalla)
            .Select(p => new UsoDelInterruptorDto(p.Key.Caja, p.Value.Caja, p.Key.Pantalla)).ToList();
    }

    /// <summary>
    /// A qué hora se apaga solo, la que aplica <see cref="RevisarAsync"/> y la que dicen la franja y el «!»: 15 minutos después de lo último
    /// que se guardó (o de prenderse), o 5 minutos después de que nadie está en sus pantallas, lo que pase primero. Vacío si no está prendido.
    /// </summary>
    private DateTime? SeApagaUtc(DateTime ahora)
    {
        if (_estado != EstadoDelInterruptor.Prendido || _encendido is not { } e)
            return null;
        var porGuardar = Max(e.DesdeUtc, _ultimoGuardadoUtc) + SinGuardar;
        return EnUso(ahora).Count > 0 ? porGuardar : Min(porGuardar, Max(_ultimaSalidaUtc, e.DesdeUtc) + FueraDeSusPantallas);
    }

    // ── Prender y apagar ─────────────────────────────────────────────────────

    /// <summary>
    /// Lo prende desde una de sus pantallas, con el permiso de esa pantalla: antes lee eleventa («Leyendo eleventa…»). Si la petición se
    /// cancela mientras lee (Esc), no se prende. Si eleventa no contesta, se prende sin esa lectura y lo dice (M7). Si la lectura no se pudo
    /// por otra cosa (el puente detenido), no se prende.
    /// </summary>
    public async Task<InterruptorDto> PrenderAsync(PosDbContext db, Caja caja, Guid usuarioId, PantallaDelInterruptor pantalla, bool otraVez, CancellationToken ct)
    {
        if (NoSePrende() is { } noSe)
            throw new InvalidOperationException(noSe);
        var control = new ServicioControl(db);
        await control.ExigirDeLaSesionAsync(usuarioId, caja.SucursalId, caja.Id, TextosDelInterruptor.PermisoDe(pantalla), ct);
        var sucursal = await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db, ct);
        // Quien lo prende está en esa pantalla: cuenta desde ya.
        Latir(caja.Id, caja.Nombre, pantalla, salir: false);
        if (Estado == EstadoDelInterruptor.Prendido)
            return Foto();
        var (como, porque) = await lectura.LeerParaPrenderAsync(ct);
        if (como == ComoSeLeyo.NoSePudo)
            throw new InvalidOperationException($"No se prendió: {porque ?? "eleventa no se pudo leer."}");
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => u.Nombre).SingleAsync(ct);
        var sinLeer = como == ComoSeLeyo.NoContesto;
        var yaEstaba = false;
        lock (_candado)
        {
            // Otra caja lo prendió mientras se leía: se queda como lo dejó.
            if (_estado == EstadoDelInterruptor.Prendido)
                yaEstaba = true;
            else
            {
                var ahora = Ahora;
                (_estado, _encendido, _ultimoGuardadoUtc, _sucursal) =
                    (EstadoDelInterruptor.Prendido, new Encendido(ahora, usuarioId, quien, caja.Id, sucursal, pantalla, sinLeer), ahora, sucursal);
            }
        }
        if (yaEstaba)
            return Foto();
        var foto = Foto();
        // La primera vez que manda el POS: desde ahí cuenta el costo capturado a mano de lo que ya está en eleventa (CatalogoParaEleventa.ArmarAsync).
        if (await db.Secuencias.FindAsync([CatalogoParaEleventa.Encendido], ct) is null)
            db.Secuencias.Add(new Secuencia { Nombre = CatalogoParaEleventa.Encendido, Valor = Ahora.Ticks });
        new ServicioControl(db).Registrar(sucursal, caja.Id, usuarioId, TextosDelInterruptor.PermisoDe(pantalla),
            $"{Renglon} · prendido · en «{TextosDelInterruptor.NombreDe(pantalla)}»{(otraVez ? ", otra vez" : "")}"
            + (sinLeer ? $", sin leer eleventa, que no contestó ({porque})" : "")
            + $"; se apaga solo a las {TextosDelInterruptor.Hora(foto.SeApagaLocal ?? default)}");
        await db.SaveChangesAsync(ct);
        log.LogInformation("Interruptor con eleventa · prendido por {Quien} en {Pantalla}{SinLeer}", quien, pantalla, sinLeer ? " sin leer eleventa" : "");
        return foto;
    }

    /// <summary>
    /// «Apagar ahora» (Configuración) o Alt+E desde la franja: lo apaga quien puede prenderlo. Si otra caja está en una de sus pantallas, lo
    /// dice y pide confirmación (<see cref="TextosDelInterruptor.CodigoEnUso"/>), salvo que ya se confirmó. Con algo de lo que sostiene
    /// «Terminando de mandar», queda así.
    /// </summary>
    public async Task<InterruptorDto> ApagarAsync(PosDbContext db, Caja caja, Guid usuarioId, bool aunqueSeUse, CancellationToken ct)
    {
        var control = new ServicioControl(db);
        var pantallas = Enum.GetValues<PantallaDelInterruptor>();
        var puede = false;
        foreach (var pantalla in pantallas)
            puede |= await control.PuedeAsync(usuarioId, TextosDelInterruptor.PermisoDe(pantalla), ct);
        if (!puede)
            throw new PermisoRequerido(AccionControlada.EditarCatalogo, NivelPermiso.NoPermitido,
                "El interruptor con eleventa lo apaga quien puede prenderlo: quien tiene el permiso de alguna de sus pantallas.");
        if (Estado != EstadoDelInterruptor.Prendido)
            return Foto();
        if (!aunqueSeUse && Foto().EnUso.Where(u => u.CajaId != caja.Id).ToList() is { Count: > 0 } otras)
            throw new RechazoConCodigo(
                string.Join(" ", otras.Select(o => $"{o.Caja} está capturando en «{TextosDelInterruptor.NombreDe(o.Pantalla)}».")) + " Si lo apagas, al guardar le "
                + "dirá que se apagó y le ofrecerá prenderlo otra vez; lo que tecleó no se pierde.", TextosDelInterruptor.CodigoEnUso, StatusCodes.Status409Conflict);
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => u.Nombre).SingleAsync(ct);
        await ApagarAsync(db, MotivoDeApagado.AMano, quien, usuarioId, caja.Id, ct);
        return Foto();
    }

    /// <summary>
    /// Lo apaga (a mano o vencido): si queda algo de lo que sostiene «Terminando de mandar», queda así. Con su renglón en la bitácora.
    /// </summary>
    private async Task ApagarAsync(PosDbContext db, MotivoDeApagado motivo, string? quien, Guid? usuarioId, Guid? cajaQueLoApago, CancellationToken ct)
    {
        var sostiene = await LoQueSostieneAsync(db, lectura.SinLeerDesdeUtc, ct);
        Encendido? encendido;
        Apagado apagado;
        lock (_candado)
        {
            if (_estado != EstadoDelInterruptor.Prendido)
                return;
            encendido = _encendido;
            var accion = encendido is { } e ? TextosDelInterruptor.PermisoDe(e.Pantalla) : AccionControlada.ConfigurarTienda;
            _apagado = apagado = new Apagado(Ahora, motivo, quien, cajaQueLoApago ?? encendido?.CajaId, accion);
            (_estado, _encendido, _terminando) = (sostiene.Faltan > 0 ? EstadoDelInterruptor.TerminandoDeMandar : EstadoDelInterruptor.Apagado, null, sostiene);
        }
        var sucursal = encendido?.SucursalId ?? await IdentidadDeLaInstalacion.SucursalRequeridaAsync(db, ct);
        var detalle = sostiene.Faltan > 0
            ? $"{Renglon} · terminando de mandar · {TextosDelInterruptor.Motivo(ApagadoDto(apagado)!)}; {TextosDelInterruptor.FaltanCambios(sostiene.Faltan)} a eleventa"
            : $"{Renglon} · apagado · {TextosDelInterruptor.Motivo(ApagadoDto(apagado)!)}";
        new ServicioControl(db).Registrar(sucursal, encendido?.CajaId, usuarioId, apagado.Accion, detalle);
        await db.SaveChangesAsync(ct);
        log.LogInformation("{Detalle}", detalle);
    }

    // ── Lo que hace solo ─────────────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var reloj2 = new PeriodicTimer(CadaRevision, reloj);
        do
        {
            try
            {
                await RevisarAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Se revisa otra vez en unos segundos: el interruptor no tumba el servicio.
                log.LogWarning(ex, "Interruptor con eleventa · no se pudo revisar: {Error}", ex.Message);
            }
        }
        while (await reloj2.WaitForNextTickAsync(ct));
    }

    /// <summary>
    /// Lo que hace solo, cada pocos segundos (las pruebas lo llaman directo): al arrancar, el estado sale de la bandeja; prendido, se apaga al
    /// vencerse; terminando de mandar, se apaga en cuanto no queda nada que lo sostenga; y el aviso de «sin leer» se quita en cuanto eleventa
    /// vuelve a leerse.
    /// </summary>
    public async Task RevisarAsync(CancellationToken ct = default)
    {
        // Una revisión a la vez: la de cada pocos segundos y la de una prueba no se enciman (ni arrancan dos veces).
        await _revisando.WaitAsync(ct);
        try
        {
            await RevisarUnaVezAsync(ct);
        }
        finally
        {
            _revisando.Release();
        }
    }

    private readonly SemaphoreSlim _revisando = new(1, 1);

    private async Task RevisarUnaVezAsync(CancellationToken ct)
    {
        if (!_arrancado)
        {
            await ArrancarAsync(ct);
            _arrancado = true;
        }
        if (!opciones.Activo)
            return;
        MotivoDeApagado? vencido = null;
        EstadoDelInterruptor estado;
        lock (_candado)
        {
            estado = _estado;
            var ahora = Ahora;
            if (_estado == EstadoDelInterruptor.Prendido && _encendido is { } e)
            {
                // Eleventa ya se leyó después de prenderse sin leerla: ya contesta.
                if (e.SinLeer && lectura.UltimaBuenaUtc is { } buena && buena > e.DesdeUtc)
                    _encendido = e with { SinLeer = false };
                if (SeApagaUtc(ahora) is { } seApaga && seApaga <= ahora)
                    vencido = Max(e.DesdeUtc, _ultimoGuardadoUtc) + SinGuardar <= ahora ? MotivoDeApagado.SinGuardar : MotivoDeApagado.SinNadie;
            }
            else
                EnUso(ahora);
        }
        if (vencido is { } motivo)
        {
            await using var alcance = alcances.CreateAsyncScope();
            await ApagarAsync(alcance.ServiceProvider.GetRequiredService<PosDbContext>(), motivo, null, null, null, ct);
            return;
        }
        if (estado != EstadoDelInterruptor.TerminandoDeMandar)
            return;
        await using (var alcance = alcances.CreateAsyncScope())
        {
            var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
            var sostiene = await LoQueSostieneAsync(db, lectura.SinLeerDesdeUtc, ct);
            Apagado? termino = null;
            lock (_candado)
            {
                if (_estado != EstadoDelInterruptor.TerminandoDeMandar)
                    return;
                _terminando = sostiene;
                if (sostiene.Faltan == 0)
                    (_estado, termino) = (EstadoDelInterruptor.Apagado, _apagado);
            }
            if (sostiene.Faltan > 0)
                return;
            var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct);
            if (sucursal is { } s)
            {
                new ServicioControl(db).Registrar(s, termino?.CajaId, null, termino?.Accion ?? AccionControlada.ConfigurarTienda,
                    $"{Renglon} · apagado · terminó de mandar a eleventa lo que se guardó con él prendido");
                await db.SaveChangesAsync(ct);
            }
            log.LogInformation("Interruptor con eleventa · terminó de mandar: apagado");
        }
    }

    /// <summary>
    /// Al arrancar: las dos columnas de antes en falso (respuesta 3 de la revisora: una en verdadero sería una trampa al volver a la versión
    /// anterior), y el estado sale de la bandeja (G2 b). Cada cosa, con su renglón; el del estado, solo si no es el que dice el último.
    /// </summary>
    private async Task ArrancarAsync(CancellationToken ct)
    {
        await using var alcance = alcances.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<PosDbContext>();
        var control = new ServicioControl(db);
        foreach (var configuracion in await db.ConfiguracionesSucursal.Where(c => c.ElPosMandaEnElCatalogo || c.RecibirEnElPos).ToListAsync(ct))
        {
            var cuales = new List<string>();
            if (configuracion.ElPosMandaEnElCatalogo)
                cuales.Add("«El POS manda en el catálogo»");
            if (configuracion.RecibirEnElPos)
                cuales.Add("«Recibir mercancía en el POS»");
            (configuracion.ElPosMandaEnElCatalogo, configuracion.RecibirEnElPos) = (false, false);
            control.Registrar(configuracion.SucursalId, null, null, AccionControlada.ConfigurarTienda,
                $"{Renglon}: {string.Join(" y ", cuales)} {(cuales.Count == 1 ? "quedó apagado" : "quedaron apagados")}; desde esta versión los reemplaza el "
                + "interruptor con eleventa, que se prende arriba de sus pantallas");
        }
        var sucursal = await IdentidadDeLaInstalacion.SucursalAsync(db, ct);
        if (opciones.Activo && sucursal is { } s)
        {
            var sostiene = await LoQueSostieneAsync(db, lectura.SinLeerDesdeUtc, ct);
            var estado = sostiene.Faltan > 0 ? EstadoDelInterruptor.TerminandoDeMandar : EstadoDelInterruptor.Apagado;
            lock (_candado)
            {
                (_estado, _terminando, _sucursal) = (estado, sostiene, s);
                _apagado = new Apagado(Ahora, MotivoDeApagado.Reinicio, null, null, AccionControlada.ConfigurarTienda);
            }
            // El renglón, si el último no dice ya ese estado: sin ninguno antes, solo si queda algo por mandar.
            var ultimo = await db.Bitacora.AsNoTracking().Where(b => b.SucursalId == s && b.Detalle.StartsWith(Renglon + " · "))
                .OrderByDescending(b => b.FechaUtc).Select(b => b.Detalle).FirstOrDefaultAsync(ct);
            var palabra = estado == EstadoDelInterruptor.TerminandoDeMandar ? "terminando de mandar" : "apagado";
            if (ultimo is null ? estado == EstadoDelInterruptor.TerminandoDeMandar : !ultimo.StartsWith($"{Renglon} · {palabra} · ", StringComparison.Ordinal))
                control.Registrar(s, null, null, AccionControlada.ConfigurarTienda, estado == EstadoDelInterruptor.TerminandoDeMandar
                    ? $"{Renglon} · terminando de mandar · se reinició el servicio; {TextosDelInterruptor.FaltanCambios(sostiene.Faltan)} a eleventa"
                    : $"{Renglon} · apagado · se reinició el servicio");
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Lo que sostiene «Terminando de mandar» (N2, con lo que angostó la revisora el 2026-12-11), y por qué tarda: los cambios pendientes de lo
    /// que eleventa ya tiene (no una baja que espera a que una caja de eleventa cobre: puede durar días), las recepciones pendientes y las altas
    /// que esas recepciones esperan. Un alta sola no lo sostiene. Lo «por revisar» tampoco: no está pendiente.
    /// </summary>
    /// <param name="sinLeerDesdeUtc">Desde cuándo la lectura no puede leer eleventa: el porqué de que tarde.</param>
    public static async Task<(int Faltan, string? Tardan)> LoQueSostieneAsync(PosDbContext db, DateTime? sinLeerDesdeUtc, CancellationToken ct = default)
    {
        var pendientes = await db.EnviosAEleventa.AsNoTracking()
            .Where(e => e.Estado == EstadoEnvioEleventa.Pendiente && (e.Tipo == TipoEnvioEleventa.Producto || e.Tipo == TipoEnvioEleventa.Recepcion || e.Tipo == TipoEnvioEleventa.AperturaDePaquete))
            .Select(e => new { e.Id, e.Tipo, e.VarianteId, e.Error }).ToListAsync(ct);
        if (pendientes.Count == 0)
            return (0, null);
        var deProductos = pendientes.Where(e => e is { Tipo: TipoEnvioEleventa.Producto, VarianteId: not null }).ToList();
        var conEleventa = await TrastiendaEnElPiloto.DeEleventaAsync(db, deProductos.Select(e => e.VarianteId!.Value), ct);
        var cambios = deProductos.Count(e => conEleventa.Contains(e.VarianteId!.Value)
            && !(e.Error?.Contains(EnvioEleventa.EsperaQueCobren, StringComparison.Ordinal) ?? false));
        var recepciones = pendientes.Where(e => e.Tipo == TipoEnvioEleventa.Recepcion).ToList();
        var ids = recepciones.Select(r => r.Id).ToList();
        var esperadas = ids.Count == 0 ? []
            : (await db.RecepcionesEnEleventa.AsNoTracking().Where(r => ids.Contains(r.EnvioId) && r.ProductoEleventa == null && r.QuitadoUtc == null)
                .Select(r => r.VarianteId).ToListAsync(ct)).ToHashSet();
        var aperturas = pendientes.Where(e => e.Tipo == TipoEnvioEleventa.AperturaDePaquete).ToList();
        var idsAperturas = aperturas.Select(a => a.Id).ToList();
        if (idsAperturas.Count > 0)
        {
            foreach (var ap in await db.AperturasEnEleventa.AsNoTracking().Where(a => idsAperturas.Contains(a.EnvioId))
                         .Select(a => new { a.OrigenId, a.ProductoOrigenEleventa, a.DestinoId, a.ProductoDestinoEleventa }).ToListAsync(ct))
            {
                if (ap.ProductoOrigenEleventa is null)
                    esperadas.Add(ap.OrigenId);
                if (ap.ProductoDestinoEleventa is null)
                    esperadas.Add(ap.DestinoId);
            }
        }
        var altas = deProductos.Count(e => !conEleventa.Contains(e.VarianteId!.Value) && esperadas.Contains(e.VarianteId!.Value));
        var faltan = cambios + recepciones.Count + aperturas.Count + altas;
        if (faltan == 0)
            return (0, null);
        var tardan = sinLeerDesdeUtc is { } desde ? $"eleventa no contesta desde las {TextosDelInterruptor.Hora(HoraMexico.ALocal(desde))}"
            : recepciones.Any(r => r.Error?.StartsWith(RecepcionesParaEleventa.EsperaElAlta, StringComparison.Ordinal) == true)
                ? "una recepción espera a que entre su alta"
            : aperturas.Any(a => a.Error?.StartsWith(AperturasParaEleventa.EsperaElAlta, StringComparison.Ordinal) == true)
                ? "una apertura de paquete espera a que entre su alta"
                : null;
        return (faltan, tardan);
    }

    private static ApagadoDto? ApagadoDto(Apagado? a) => a is null ? null : new ApagadoDto(HoraMexico.ALocal(a.Utc), a.Motivo, a.Quien);

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
