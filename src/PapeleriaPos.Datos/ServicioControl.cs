using System.Collections.Concurrent;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Datos;

/// <summary>
/// Revisa los permisos de cada usuario (entrega 1), da y gasta autorizaciones y escribe la bitácora. Todo lo que pasa por
/// aquí lo decide el servicio, no la pantalla: así no se puede saltar el control desde otra caja o llamando a la API directo.
/// Los permisos son del usuario: la sucursal que reciben los métodos ya no cambia lo que puede, solo dice qué usuarios
/// entran en esa caja (quién autoriza) y dónde queda la bitácora.
/// </summary>
public sealed class ServicioControl(PosDbContext db)
{
    /// <summary>Uno a la vez en cada base, que en la tienda es todo el servicio: <see cref="VerificarPinAsync"/>.</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> UnPinALaVez = new();

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>Los permisos de un usuario, uno por acción (el que no esté, «No»).</summary>
    public async Task<PermisosDeUsuario> PermisosAsync(Guid usuarioId, CancellationToken ct = default) =>
        new(await db.PermisosUsuario.AsNoTracking().Where(p => p.UsuarioId == usuarioId)
            .Select(p => new Permiso(p.Accion, p.Nivel, p.UmbralCentavos, p.PideMotivo)).ToListAsync(ct));

    /// <summary>Los permisos por defecto: con ellos empieza cada usuario nuevo.</summary>
    public async Task<PermisosDeUsuario> DefectoAsync(CancellationToken ct = default) =>
        new(await db.PermisosUsuario.AsNoTracking().Where(p => p.UsuarioId == null)
            .Select(p => new Permiso(p.Accion, p.Nivel, p.UmbralCentavos, p.PideMotivo)).ToListAsync(ct));

    /// <summary>
    /// Los usuarios activos que entran en las cajas de la sucursal (los de ella y los que no tienen sucursal), con sus
    /// permisos: de entre ellos sale quién autoriza y quién puede. Sin sucursal, todos los activos. También los que todavía no
    /// tienen PIN (vinieron de eleventa): tienen su ficha, pero no se les nombra para autorizar (<see cref="Permisos.EnOrden"/>).
    /// </summary>
    public async Task<List<UsuarioConPermisos>> UsuariosQueEntranAsync(Guid? sucursalId, CancellationToken ct = default)
    {
        var usuarios = await db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && (sucursalId == null || u.SucursalId == null || u.SucursalId == sucursalId))
            .Select(u => new { u.Id, u.NombreUsuario, u.Nombre, TienePin = u.PinHash != "" }).ToListAsync(ct);
        var ids = usuarios.Select(u => (Guid?)u.Id).ToList();
        var permisos = (await db.PermisosUsuario.AsNoTracking().Where(p => ids.Contains(p.UsuarioId))
                .Select(p => new { p.UsuarioId, Permiso = new Permiso(p.Accion, p.Nivel, p.UmbralCentavos, p.PideMotivo) }).ToListAsync(ct))
            .ToLookup(p => p.UsuarioId!.Value, p => p.Permiso);
        return usuarios.Select(u => new UsuarioConPermisos(u.Id, u.NombreUsuario, u.Nombre, new PermisosDeUsuario(permisos[u.Id]), u.TienePin)).ToList();
    }

    public async Task<DecisionPermiso> EvaluarAsync(Guid usuarioId, Guid sucursalId, AccionControlada accion, long? monto = null, CancellationToken ct = default)
    {
        await UsuarioAsync(usuarioId, ct);
        return Permisos.Evaluar(await PermisosAsync(usuarioId, ct), accion, monto);
    }

    /// <summary>Lo puede hacer sin pedir autorización (y está activo): el costo que se le enseña, una pestaña.</summary>
    public async Task<bool> PuedeAsync(Guid usuarioId, AccionControlada accion, CancellationToken ct = default) =>
        await db.Usuarios.AnyAsync(u => u.Id == usuarioId && u.Activo, ct)
        && Permisos.Evaluar(await PermisosAsync(usuarioId, ct), accion).Nivel == NivelPermiso.Permitido;

    /// <summary>Los usuarios activos de la sucursal que pueden hacer la acción, por su nombre (el corte del turno).</summary>
    public async Task<List<QuienAutoriza>> QuienesPuedenAsync(Guid sucursalId, AccionControlada accion, CancellationToken ct = default) =>
        Permisos.QuienesPueden(await UsuariosQueEntranAsync(sucursalId, ct), accion);

    /// <summary>
    /// Quien entró, con todo lo que puede y quién autoriza cada cosa (de entre los que entran en las cajas de la sucursal),
    /// en una sola consulta: la caja pinta con esto. Sin sucursal (entró sin caja: el celular), con todos los activos.
    /// </summary>
    public async Task<SesionDto> SesionAsync(Usuario usuario, Guid? sucursalId, CancellationToken ct = default)
    {
        var usuarios = await UsuariosQueEntranAsync(sucursalId, ct);
        var propios = usuarios.FirstOrDefault(u => u.Id == usuario.Id)?.Permisos ?? await PermisosAsync(usuario.Id, ct);
        return new SesionDto(usuario.Id, usuario.Nombre, usuario.Rol, Permisos.DeLaSesion(propios, usuarios, usuario.Id),
            FichasEntrada.Resumen(propios, await DefectoAsync(ct)));
    }

    /// <summary>
    /// Para lo que no se autoriza en el momento (catálogo, compras, inventario): o el usuario lo puede hacer o no. La
    /// bitácora la escribe quien llama, junto con la operación.
    /// </summary>
    public async Task ExigirAsync(Guid usuarioId, Guid sucursalId, AccionControlada accion, string mensaje, CancellationToken ct = default)
    {
        if ((await EvaluarAsync(usuarioId, sucursalId, accion, ct: ct)).Nivel != NivelPermiso.Permitido)
            throw new PermisoRequerido(accion, NivelPermiso.NoPermitido, mensaje);
    }

    /// <summary>
    /// Quien puede autorizar se identifica con su usuario y PIN (en la caja, con su ficha) para una acción. Si no puede
    /// autorizarla, queda en la bitácora como negada.
    /// </summary>
    /// <param name="sinPinDeAntes">
    /// Quien administra con un PIN de antes de la red cifrada (o de menos cifras) no autoriza hasta poner el nuevo (auditoría 2, 2G,
    /// decisión 2, b). Lo pide el servicio; las pruebas dentro del mismo proceso, no.
    /// </param>
    public async Task<Autorizacion> AutorizarAsync(
        AccionControlada accion, Guid sucursalId, Guid? cajaId, Guid solicitanteId, string usuario, string pin, long? monto, string detalle,
        CancellationToken ct = default, bool sinPinDeAntes = false, bool porElHttpDeLaRed = false)
    {
        // El detalle lo arma la caja, y una de antes todavía nombra el documento: aquí se quita (revisión del PR #286).
        detalle = await SinNombreDeDocumento.LimpiarAsync(db, sucursalId, accion, detalle, ct);
        var nombre = usuario.Trim().ToLower();
        var (autorizador, resultado) = await VerificarPinAsync(u => u.NombreUsuario == nombre, pin, sucursalId, ct);
        var permisos = resultado == ResultadoPin.Correcto ? await PermisosAsync(autorizador!.Id, ct) : null;
        var puede = permisos is not null && Permisos.PuedeAutorizar(permisos, accion, monto);
        // Quien administra no autoriza en una caja que todavía habla sin cifrar (auditoría 2, 2G, decisión 2, b): su PIN viajaría en claro.
        if (puede && porElHttpDeLaRed && PinDeQuienAdministra.Administra(permisos!))
        {
            Registrar(sucursalId, cajaId, solicitanteId, accion, $"Autorización negada: {autorizador!.Nombre} no autoriza en una caja sin cifrar. {detalle}",
                Permisos.MontoParaBitacora(accion, monto), null, autorizador.Id, ResultadoBitacora.Negado);
            await db.SaveChangesAsync(ct);
            throw new PermisoRequerido(accion, NivelPermiso.NoPermitido, PinDeQuienAdministra.ActualizaEstaCaja);
        }
        if (puede && sinPinDeAntes && PinDeQuienAdministra.PorCambiar(PinDeQuienAdministra.Administra(permisos!), autorizador!.PinHash, pin))
        {
            Registrar(sucursalId, cajaId, solicitanteId, accion, $"Autorización negada: {autorizador.Nombre} todavía no pone su PIN nuevo. {detalle}",
                Permisos.MontoParaBitacora(accion, monto), null, autorizador.Id, ResultadoBitacora.Negado);
            await db.SaveChangesAsync(ct);
            throw new PermisoRequerido(accion, NivelPermiso.NoPermitido, PinDeQuienAdministra.PonloEnLaPrincipal);
        }

        if (!puede)
        {
            Registrar(sucursalId, cajaId, solicitanteId, accion, $"Autorización negada: {detalle}", Permisos.MontoParaBitacora(accion, monto), null,
                autorizador?.Id, ResultadoBitacora.Negado);
            await db.SaveChangesAsync(ct);
            throw new InvalidOperationException(resultado switch
            {
                ResultadoPin.Bloqueado => "Demasiados intentos: espera unos minutos.",
                ResultadoPin.Correcto => $"{autorizador!.Nombre} no puede autorizar esto.",
                ResultadoPin.SinPin => $"{autorizador!.Nombre} todavía no tiene PIN: el dueño se lo pone en Configuración › Usuarios y permisos.",
                _ => "Usuario o PIN incorrecto.",
            });
        }

        var autorizacion = new Autorizacion
        {
            Accion = accion,
            SucursalId = sucursalId,
            CajaId = cajaId,
            SolicitanteId = solicitanteId,
            AutorizadorId = autorizador!.Id,
            MontoCentavos = monto,
            Detalle = detalle,
            CreadaUtc = Ahora,
            VenceUtc = Ahora + Autorizacion.VigenciaDe(accion),
        };
        db.Autorizaciones.Add(autorizacion);
        await db.SaveChangesAsync(ct);
        return autorizacion;
    }

    /// <summary>
    /// Revisa que el usuario pueda hacer la acción y la deja en la bitácora (sin guardar: se guarda junto con la
    /// operación). Si requiere autorización, gasta la que se mande; sin ella, o si no está permitida, falla.
    /// </summary>
    /// <param name="montoBitacora">Lo que va en la bitácora si no es <paramref name="monto"/> (en un descuento, el monto es el porcentaje).</param>
    public async Task RequerirAsync(
        Guid usuarioId, Guid sucursalId, Guid? cajaId, AccionControlada accion, long? monto, string detalle, Guid? autorizacionId = null,
        string? motivo = null, Guid? ventaId = null, CancellationToken ct = default, long? montoBitacora = null)
    {
        var registrado = montoBitacora ?? Permisos.MontoParaBitacora(accion, monto);
        var decision = await EvaluarAsync(usuarioId, sucursalId, accion, monto, ct);
        if (decision.PideMotivo && string.IsNullOrWhiteSpace(motivo))
            throw new ArgumentException("Esta acción lleva motivo.");
        var texto = string.IsNullOrWhiteSpace(motivo) ? detalle : $"{detalle}. Motivo: {motivo.Trim()}";

        switch (decision.Nivel)
        {
            case NivelPermiso.Permitido:
                Registrar(sucursalId, cajaId, usuarioId, accion, texto, registrado, ventaId, null, ResultadoBitacora.Hecho);
                return;
            case NivelPermiso.NoPermitido:
                throw new PermisoRequerido(accion, NivelPermiso.NoPermitido, Permisos.SinPermiso(accion));
        }

        if (autorizacionId is not { } id || await db.Autorizaciones.FindAsync([id], ct) is not { } autorizacion)
            throw new PermisoRequerido(accion, NivelPermiso.RequiereAutorizacion, await QuienAutorizaAsync(usuarioId, sucursalId, accion, monto, ct));
        // Solo la gasta quien la pidió y, si dice caja, en esa caja (auditoría 2, 2G decisión 5 y A9-10); además quien la dio tiene que
        // poder hacerlo por el monto real (A9-04). Revisar y Usar lanzan AutorizacionYaNoSirve para que la caja suelte la autorización vieja.
        autorizacion.Revisar(accion, sucursalId, monto, Ahora, usuarioId, cajaId);
        await QuienAutorizoPuedeAsync(autorizacion, usuarioId, sucursalId, accion, monto, ct);
        autorizacion.Usar(accion, sucursalId, monto, Ahora, usuarioId, cajaId);
        Registrar(sucursalId, cajaId, usuarioId, accion, autorizacion.PorTelegram ? $"{texto} (autorizado por Telegram)" : texto, registrado, ventaId,
            autorizacion.AutorizadorId, ResultadoBitacora.Autorizado);
    }

    /// <summary>
    /// Un registro de la bitácora que hizo una caja sin conexión. Guarda; si ya llegó antes, no lo repite. Lo que anotó el cobro
    /// sin conexión de una venta que sí había quedado en línea (la caja dejó de esperar la respuesta y la cobró con su copia,
    /// entrega 5, parte 2) tampoco: el cobro en línea ya dejó lo suyo, y la de la caja no se guardó. Va a la sucursal de la caja (la que
    /// diga el renglón no cuenta) y con «subió sin conexión»; lo que no cuadra, «Por revisar» (<see cref="RevisionDeLaBandeja.RenglonAsync"/>,
    /// auditoría 2, A9-02).
    /// </summary>
    /// <param name="cajaId">La caja de la llave con que subió.</param>
    public async Task RegistrarDeContingenciaAsync(BitacoraContingenciaDto b, Guid cajaId, CancellationToken ct = default)
    {
        if (await db.Bitacora.AnyAsync(x => x.Id == b.Id, ct))
            return;
        if (b.VentaId is { } ventaId && LoDelCobro.Contains(b.Accion) && await db.Ventas.AnyAsync(v => v.Id == ventaId && !v.EnContingencia, ct))
            return;
        var sucursalId = await db.Cajas.Where(c => c.Id == cajaId).Select(c => (Guid?)c.SucursalId).FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("La caja no existe.");
        // Con su venta es el precio de un producto, no una impresión (como en LimpiarLoGuardadoAsync). Sin ella, con todas las impresiones:
        // la de ese precio pudo cobrarse sin conexión antes de que esto llegara.
        var detalle = b.VentaId is null ? await SinNombreDeDocumento.LimpiarAsync(db, sucursalId, b.Accion, b.Detalle, ct, soloPorCobrar: false) : b.Detalle;
        db.Bitacora.Add(await new RevisionDeLaBandeja(db).RenglonAsync(b with { CajaId = cajaId }, sucursalId, detalle, ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Lo que anota el cobro, en línea y sin conexión, de su propia venta.</summary>
    private static readonly HashSet<AccionControlada> LoDelCobro = [AccionControlada.CambiarPrecio, AccionControlada.Descuento, AccionControlada.ExcederLimiteCredito];

    /// <summary>Agrega a la bitácora sin guardar.</summary>
    public Bitacora Registrar(
        Guid sucursalId, Guid? cajaId, Guid? usuarioId, AccionControlada accion, string detalle, long? monto = null, Guid? ventaId = null,
        Guid? autorizoId = null, ResultadoBitacora resultado = ResultadoBitacora.Hecho) =>
        db.Bitacora.Add(new Bitacora
        {
            SucursalId = sucursalId,
            CajaId = cajaId,
            UsuarioId = usuarioId,
            Accion = accion,
            Detalle = detalle,
            MontoCentavos = monto,
            VentaId = ventaId,
            AutorizoId = autorizoId,
            Resultado = resultado,
            FechaUtc = Ahora,
        }).Entity;

    /// <summary>
    /// Lo que se cambia con la sesión, sin volver a escribir el PIN (la Configuración nueva, entrega 7, como «Usuarios y
    /// permisos»): quien entró a la caja tiene que tener la acción en «Puede». Si no, el error dice quién la tiene y el
    /// intento queda en la bitácora. Va antes de tocar nada: si no puede, guarda solo el intento.
    /// </summary>
    public async Task ExigirDeLaSesionAsync(Guid usuarioId, Guid sucursalId, Guid? cajaId, AccionControlada accion, CancellationToken ct = default)
    {
        if ((await EvaluarAsync(usuarioId, sucursalId, accion, ct: ct)).Nivel == NivelPermiso.Permitido)
            return;
        Registrar(sucursalId, cajaId, usuarioId, accion, "Intento sin permiso", resultado: ResultadoBitacora.Negado);
        await db.SaveChangesAsync(ct);
        throw await SinPermisoAsync(sucursalId, accion, ct);
    }

    /// <summary>
    /// Lo más delicado (restaurar un respaldo, 2026-10-23): además de la acción en «Puede», quien entró vuelve a escribir su PIN,
    /// con los mismos intentos que al entrar. Si no es, el intento queda en la bitácora como negado; después de varios, espera unos
    /// minutos. Va después de <see cref="ExigirDeLaSesionAsync"/> y antes de tocar nada.
    /// </summary>
    /// <param name="que">Lo que se iba a hacer, para la bitácora: «restaurar el respaldo pos-2026-10-22-z-2131.db».</param>
    public async Task ConfirmarPinAsync(Guid usuarioId, string? pin, Guid sucursalId, Guid? cajaId, AccionControlada accion, string que,
        CancellationToken ct = default)
    {
        _ = await UsuarioAsync(usuarioId, ct);
        var (_, resultado) = await VerificarPinAsync(u => u.Id == usuarioId, pin ?? "", sucursalId, ct);
        if (resultado != ResultadoPin.Correcto)
            Registrar(sucursalId, cajaId, usuarioId, accion, resultado == ResultadoPin.Bloqueado ? $"Demasiados intentos de PIN al {que}" : $"PIN incorrecto al {que}",
                resultado: ResultadoBitacora.Negado);
        // Los intentos fallidos (y volver a cero con el bueno) se guardan como al entrar.
        await db.SaveChangesAsync(ct);
        if (resultado == ResultadoPin.Bloqueado)
            throw new InvalidOperationException("Demasiados intentos: espera unos minutos.");
        if (resultado != ResultadoPin.Correcto)
            throw new InvalidOperationException("Ese no es tu PIN.");
    }

    /// <summary>Lo que se consulta con la sesión (la bitácora): quien entró tiene que tener la acción en «Puede». No queda en la bitácora.</summary>
    public async Task ExigirParaVerAsync(Guid usuarioId, Guid sucursalId, AccionControlada accion, CancellationToken ct = default)
    {
        if ((await EvaluarAsync(usuarioId, sucursalId, accion, ct: ct)).Nivel != NivelPermiso.Permitido)
            throw await SinPermisoAsync(sucursalId, accion, ct);
    }

    /// <summary>«Esto lo hace quien tiene el permiso «…»: Carmen o Luis.», con quienes lo tienen en la sucursal.</summary>
    private async Task<PermisoRequerido> SinPermisoAsync(Guid sucursalId, AccionControlada accion, CancellationToken ct) =>
        new(accion, NivelPermiso.NoPermitido, Permisos.QuienLoHace(accion, await QuienesPuedenAsync(sucursalId, accion, ct)));

    /// <summary>
    /// Usuario y PIN de alguien con la acción en «Puede», donde todavía se piden: dar de alta una caja (antes de que haya
    /// sesión, abierto en la red sin la llave de una caja), Telegram (en pausa, se queda como estaba) y verificar una
    /// transferencia. Aquí se escribe el usuario: a quien está dado de baja o todavía no tiene PIN se le dice lo mismo que a uno
    /// que no existe (revisión del PR #144), y escribiendo usuarios no se sabe quién es de la tienda.
    /// </summary>
    public async Task<Usuario> IdentificarAsync(string usuario, string pin, Guid sucursalId, AccionControlada accion, CancellationToken ct = default)
    {
        var nombre = usuario.Trim().ToLower();
        var (encontrado, resultado) = await VerificarPinAsync(u => u.NombreUsuario == nombre && u.Activo, pin, sucursalId, ct);
        var puede = resultado == ResultadoPin.Correcto
            && Permisos.Evaluar(await PermisosAsync(encontrado!.Id, ct), accion).Nivel == NivelPermiso.Permitido;
        // Sin renglón si el usuario no existe o ya está bloqueado: esos los puede repetir cualquiera en la red sin llave, y sacarían de
        // la bitácora lo que de verdad pasó (auditoría, 2026-11-04). El intento ya se guardó: un error aquí no lo deshace.
        if (!puede && encontrado is not null && resultado != ResultadoPin.Bloqueado)
        {
            Registrar(sucursalId, null, encontrado.Id, accion, "Intento sin permiso", resultado: ResultadoBitacora.Negado);
            await db.SaveChangesAsync(ct);
        }
        return resultado switch
        {
            ResultadoPin.Correcto when puede => encontrado!,
            ResultadoPin.Correcto => throw new InvalidOperationException(Permisos.QuienLoHace(accion, await QuienesPuedenAsync(sucursalId, accion, ct))),
            ResultadoPin.Bloqueado => throw new InvalidOperationException("Demasiados intentos: espera unos minutos."),
            _ => throw new InvalidOperationException("Usuario o PIN incorrecto."),
        };
    }

    /// <summary>
    /// Buscar al usuario, revisar su PIN y guardar el intento, de uno en uno en todo el servicio (auditoría, 2026-11-04). A la vez, cada
    /// quien leía el mismo contador y varios intentos contaban como uno: con 16 a la vez se bloqueaba a los 80. Así además el cálculo
    /// del PIN ocupa un solo procesador aunque lleguen muchos, y no le quita tiempo al cobro. El intento se guarda antes de cualquier
    /// renglón, para que un error del renglón no lo deshaga. Al bloquearse la cuenta queda un renglón, una sola vez cada bloqueo.
    /// </summary>
    /// <param name="sucursalId">La del renglón; vacío: la del usuario o, si es de todas (el dueño), la de esta instalación.</param>
    public async Task<(Usuario? Usuario, ResultadoPin? Resultado)> VerificarPinAsync(Expression<Func<Usuario, bool>> quien, string pin, Guid? sucursalId = null,
        CancellationToken ct = default)
    {
        var candado = UnPinALaVez.GetOrAdd(db.Database.GetConnectionString() ?? "", _ => new SemaphoreSlim(1, 1));
        await candado.WaitAsync(ct);
        try
        {
            if (await db.Usuarios.SingleOrDefaultAsync(quien, ct) is not { } usuario)
                return (null, null);
            // Pudo venir de antes en esta misma consulta (el permiso): lo que cuenta es lo que otro acaba de guardar.
            await db.Entry(usuario).ReloadAsync(ct);
            var yaBloqueado = usuario.BloqueadoHastaUtc is { } hasta && Ahora < hasta;
            var resultado = usuario.VerificarPin(pin, Ahora);
            await db.SaveChangesAsync(ct);
            if (resultado == ResultadoPin.Bloqueado && !yaBloqueado
                && (sucursalId ?? usuario.SucursalId ?? await IdentidadDeLaInstalacion.SucursalAsync(db, ct)) is { } sucursal)
            {
                Registrar(sucursal, null, usuario.Id, AccionControlada.EditarReglas, $"Demasiados PIN incorrectos: {usuario.Nombre} espera unos minutos para entrar",
                    resultado: ResultadoBitacora.Negado);
                await db.SaveChangesAsync(ct);
            }
            return (usuario, resultado);
        }
        finally
        {
            candado.Release();
        }
    }

    /// <summary>
    /// Al gastar una autorización, quien la dio tiene que poder hacerlo por lo que de verdad se hace (auditoría 2, A9-04): una que se pidió
    /// sin monto (la merma y el ajuste, cuyo costo la caja no ve) ya no vale por cualquier monto, y una que se dio antes de que le bajaran el
    /// límite tampoco. Si no puede, la autorización no se gasta y el error dice quién sí; con el código de «ya no sirve», la caja la suelta.
    /// </summary>
    public async Task QuienAutorizoPuedeAsync(Autorizacion autorizacion, Guid usuarioId, Guid sucursalId, AccionControlada accion, long? monto,
        CancellationToken ct = default)
    {
        if (await db.Usuarios.AnyAsync(u => u.Id == autorizacion.AutorizadorId && u.Activo, ct)
            && Permisos.PuedeAutorizar(await PermisosAsync(autorizacion.AutorizadorId, ct), accion, monto))
            return;
        var quien = await db.Usuarios.Where(u => u.Id == autorizacion.AutorizadorId).Select(u => u.Nombre).FirstOrDefaultAsync(ct) ?? "Quien autorizó";
        throw new AutorizacionYaNoSirve(accion, $"{quien} no puede autorizar esto por ese monto. {await QuienAutorizaAsync(usuarioId, sucursalId, accion, monto, ct)}");
    }

    /// <summary>
    /// A quien le falta la autorización: «Esto lo autoriza Encargado de prueba o Dueño de prueba.», con los que pueden por
    /// ese monto (sin quien la pide).
    /// </summary>
    private async Task<string> QuienAutorizaAsync(Guid usuarioId, Guid sucursalId, AccionControlada accion, long? monto, CancellationToken ct)
    {
        var quienes = Permisos.EnOrden((await UsuariosQueEntranAsync(sucursalId, ct))
                .Where(u => u.Id != usuarioId && Permisos.PuedeAutorizar(u.Permisos, accion, monto)))
            .Select(u => new QuienAutoriza(u.Usuario, u.Nombre)).ToList();
        return quienes.Count == 0 ? "Esto requiere autorización." : $"Esto lo autoriza {Permisos.Nombres(quienes)}.";
    }

    /// <summary>Lo que pasó en la sucursal entre dos momentos, lo más reciente primero.</summary>
    public async Task<List<(Bitacora Registro, string? Usuario, string? Autorizo)>> ConsultarAsync(
        Guid sucursalId, DateTime desdeUtc, DateTime hastaUtc, AccionControlada? accion = null, Guid? personaId = null, bool soloSinUsuario = false,
        CancellationToken ct = default)
    {
        var consulta = db.Bitacora.AsNoTracking()
            .Where(b => b.SucursalId == sucursalId && b.FechaUtc >= desdeUtc && b.FechaUtc < hastaUtc);
        if (accion is { } a)
            consulta = consulta.Where(b => b.Accion == a);
        if (soloSinUsuario)
            consulta = consulta.Where(b => b.UsuarioId == null && b.AutorizoId == null);
        else if (personaId is { } p)
            consulta = consulta.Where(b => b.UsuarioId == p || b.AutorizoId == p);

        var registros = await consulta
            .OrderByDescending(b => b.FechaUtc)
            .Take(BitacoraDto.Tope)
            .ToListAsync(ct);
        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return registros.Select(r => (r, r.UsuarioId is { } u ? nombres.GetValueOrDefault(u) : null,
            r.AutorizoId is { } auth ? nombres.GetValueOrDefault(auth) : null)).ToList();
    }

    /// <summary>
    /// Las personas que aparecen en la bitácora de esa sucursal en ese periodo (como quien hizo la acción o quien la autorizó),
    /// más «Sin usuario» si hubo renglones sin usuario (como los del interruptor con eleventa).
    /// </summary>
    public async Task<List<PersonaBitacoraDto>> PersonasEnBitacoraAsync(
        Guid sucursalId, DateTime desdeUtc, DateTime hastaUtc, CancellationToken ct = default)
    {
        var ids = await db.Bitacora.AsNoTracking()
            .Where(b => b.SucursalId == sucursalId && b.FechaUtc >= desdeUtc && b.FechaUtc < hastaUtc)
            .Select(b => new { b.UsuarioId, b.AutorizoId })
            .ToListAsync(ct);
        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var personas = ids
            .SelectMany(x => new[] { x.UsuarioId, x.AutorizoId })
            .OfType<Guid>()
            .Distinct()
            .Select(id => new PersonaBitacoraDto(id, nombres.GetValueOrDefault(id, "—")))
            .OrderBy(p => p.Nombre, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (ids.Any(x => x.UsuarioId is null && x.AutorizoId is null))
            personas.Add(new PersonaBitacoraDto(null, "Sin usuario"));
        return personas;
    }

    private async Task<Usuario> UsuarioAsync(Guid usuarioId, CancellationToken ct) =>
        await db.Usuarios.FindAsync([usuarioId], ct) is { Activo: true } u ? u : throw new InvalidOperationException("El usuario no existe o está inactivo.");
}
