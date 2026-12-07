using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>Lo que subió con una venta cobrada sin conexión y que el servicio vuelve a revisar (<see cref="RevisionDeLaBandeja"/>).</summary>
/// <param name="Autorizaciones">Lo que se autorizó en la caja (<see cref="VentaContingenciaDto.Autorizaciones"/>); vacío en una caja de antes.</param>
/// <param name="Comunes">
/// Lo que la caja cobró como artículo común, por su descripción (<see cref="Clave"/>): no lo que entra así porque ya no se pudo armar con su
/// producto.
/// </param>
public sealed record RevisionDeLaVenta(IReadOnlyList<AutorizacionSinConexionDto>? Autorizaciones, IReadOnlySet<string> Comunes)
{
    public static RevisionDeLaVenta De(VentaContingenciaDto v) =>
        new(v.Autorizaciones, v.Lineas.Where(l => l.VarianteId is null).Select(l => Clave(l.Descripcion)).ToHashSet(StringComparer.Ordinal));

    public static string Clave(string? descripcion) => (descripcion ?? "").Trim().ToUpperInvariant();
}

/// <summary>
/// La bandeja sin conexión (auditoría 2, A9-01 y A9-02). Lo que sube ya pasó en la caja (se cobró, salió el efectivo, se cerró el turno) y no
/// se rechaza: se perdería lo que sí pasó. Pero el servicio lo revisa con sus permisos, como si hubiera llegado en línea, y lo que no habría
/// pasado queda en la bitácora «Por revisar» (<see cref="ResultadoBitacora.PorRevisar"/>; decisión del dueño D3, 2026-12-03), con la hora en
/// que llegó, para que lo vea quien revisa el corte de ese día. Lo que la caja anotó en su bitácora se guarda con su hora y, si es de otro
/// día y es algo para revisar, sale también el día que llega (<see cref="ElDiaQueLlega"/>). La caja de verdad revisa lo mismo con su copia, así que lo que ella hace
/// sin conexión pasa limpio; lo que no, se mandó a mano con su llave. No pide PIN ni autorizaciones nuevas. Quien llama guarda.
/// </summary>
public sealed class RevisionDeLaBandeja(PosDbContext db)
{
    /// <summary>Lo que se le perdona al reloj de una caja hacia adelante: el de una PC puede ir unos minutos adelantado.</summary>
    public static readonly TimeSpan RelojAdelantado = TimeSpan.FromMinutes(10);

    /// <summary>Al final del detalle de todo lo que sube con la bandeja: la consulta de la bitácora lo enseña así.</summary>
    public const string SubioSinConexion = " · subió sin conexión";

    /// <summary>En el renglón del día que llega (<see cref="ElDiaQueLlega"/>): su hora es la de la caja principal, no la de la caja.</summary>
    public const string LoAnotoLaCaja = " · lo anotó la caja el ";

    /// <summary>
    /// Lo que la caja anota sin conexión (<c>Contingencia</c>): lo del cobro, las entradas y salidas, quitar un renglón y las dos notas de
    /// «Configuración de la tienda» (lo que no subió y ya se anotó en eleventa, la base dañada que ya se revisó). Un intento negado puede ser
    /// de cualquier acción que pide autorización: no cambia nada.
    /// </summary>
    private static readonly HashSet<AccionControlada> LoQueAnotaLaCaja =
    [
        AccionControlada.CambiarPrecio, AccionControlada.Descuento, AccionControlada.ExcederLimiteCredito, AccionControlada.CobrarSinTicket,
        AccionControlada.EntradaEfectivo, AccionControlada.SalidaEfectivo, AccionControlada.QuitarProducto, AccionControlada.ConfigurarTienda,
    ];

    /// <summary>Lo del cobro que la caja autoriza sin conexión: llega con su venta.</summary>
    private static readonly HashSet<AccionControlada> LoDelCobro = [AccionControlada.CambiarPrecio, AccionControlada.Descuento, AccionControlada.ExcederLimiteCredito];

    private readonly Dictionary<Guid, PermisosDeUsuario?> _permisos = [];

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Una venta cobrada sin conexión: el precio cambiado, el descuento, debajo del costo, el artículo común y lo fiado de más, cada uno con
    /// los permisos del servicio de quien la cobró. Lo que pedía autorización vale con la que trae la venta, si quien la dio la puede dar.
    /// Va antes de sacar lo vendido del inventario, como en línea (debajo del costo se calcula con la existencia de antes).
    /// </summary>
    public async Task VentaAsync(Venta venta, int folio, DateTime cobradaUtc, FiadoSinConexion? fiado, RevisionDeLaVenta revision, CancellationToken ct = default)
    {
        var faltas = new List<(AccionControlada Accion, string Que, long? Monto)>();
        foreach (var cambiada in venta.Lineas.Where(l => l.PrecioCambiado))
            if (await FaltaAsync(venta.CajeroId, AccionControlada.CambiarPrecio, cambiada.ImporteCentavos, revision.Autorizaciones, ct) is { } falta)
                faltas.Add((AccionControlada.CambiarPrecio,
                    $"el precio de «{cambiada.Descripcion}» ({AlertasTelegram.Dinero(cambiada.PrecioOriginalCentavos.GetValueOrDefault())} → "
                    + $"{AlertasTelegram.Dinero(cambiada.PrecioCentavos)}), {falta}", cambiada.ImporteCentavos));

        if (venta.DescuentoCentavos > 0)
        {
            var delCliente = venta.ClienteId is { } clienteId
                ? await db.ClientesRegistrados.Where(c => c.Id == clienteId).Select(c => (int?)c.DescuentoCentesimas).FirstOrDefaultAsync(ct)
                : null;
            var revisar = venta.DescuentoARevisar(delCliente is > 0 ? delCliente : null);
            var detalle = $"un descuento de {AlertasTelegram.Dinero(venta.DescuentoCentavos)} (hasta {Permisos.TextoMonto(AccionControlada.Descuento, revisar)})";
            if (revisar > 0 && await FaltaAsync(venta.CajeroId, AccionControlada.Descuento, revisar, revision.Autorizaciones, ct) is { } falta)
                faltas.Add((AccionControlada.Descuento, $"{detalle}, {falta}", venta.DescuentoCentavos));
            else if (venta.HayDescuentoSinMotivo && !Permisos.DescuentoSinMotivo(await DecisionAsync(venta.CajeroId, AccionControlada.Descuento, revisar, ct)))
                faltas.Add((AccionControlada.Descuento, $"{detalle} sin motivo", venta.DescuentoCentavos));
        }

        // Sin conexión la caja no sabe el costo y no lo pregunta: lo que quedó debajo sin poder venderlo así se revisa aquí.
        var bajoCosto = await new RegistroCaja(db).BajoCostoAsync(venta, ct);
        if (bajoCosto.Count > 0
            && (await DecisionAsync(venta.CajeroId, AccionControlada.VenderBajoCosto, bajoCosto.Sum(b => b.Costo - b.Linea.ImporteCentavos), ct)).Nivel != NivelPermiso.Permitido)
            faltas.Add((AccionControlada.VenderBajoCosto,
                $"con descuento quedaron debajo del costo {string.Join(", ", bajoCosto.Select(b => $"«{b.Linea.Descripcion}»"))}, sin autorización",
                bajoCosto.Sum(b => b.Costo - b.Linea.ImporteCentavos)));

        // El artículo común, como en línea y en el celular: solo quien lo tiene en «Puede» (A9-03).
        var comunes = venta.Lineas.Where(l => l.VarianteId is null && !l.EsImpresiones && revision.Comunes.Contains(RevisionDeLaVenta.Clave(l.Descripcion))).ToList();
        if (comunes.Count > 0 && (await DecisionAsync(venta.CajeroId, AccionControlada.ArticuloComun, null, ct)).Nivel != NivelPermiso.Permitido)
            faltas.Add((AccionControlada.ArticuloComun, $"el artículo común {string.Join(", ", comunes.Select(c => $"«{c.Descripcion}»"))}, sin el permiso",
                comunes.Sum(c => c.ImporteCentavos)));

        if (fiado is { ExcesoAutorizadoCentavos: > 0 and var exceso }
            && await FaltaAsync(venta.CajeroId, AccionControlada.ExcederLimiteCredito, exceso, revision.Autorizaciones, ct) is { } sinLimite)
            faltas.Add((AccionControlada.ExcederLimiteCredito, $"fió {AlertasTelegram.Dinero(exceso)} más allá del límite del cliente, {sinLimite}", exceso));

        foreach (var (accion, que, monto) in faltas)
            PorRevisar(venta.SucursalId, venta.CajaId, venta.CajeroId, accion,
                $"La venta {Folios.Texto(venta.Serie, folio)}, cobrada sin conexión a las {HoraMexico.ALocal(cobradaUtc):HH:mm}: {que}", monto, venta.Id);
    }

    /// <summary>Una entrada o salida de efectivo hecha sin conexión: con su motivo y el permiso de quien la hizo, como en línea.</summary>
    public async Task MovimientoAsync(MovimientoCaja movimiento, Turno turno, CancellationToken ct = default)
    {
        var entrada = movimiento.Tipo == TipoMovimientoCaja.Entrada;
        var accion = entrada ? AccionControlada.EntradaEfectivo : AccionControlada.SalidaEfectivo;
        var faltas = new List<string>();
        if ((await DecisionAsync(movimiento.UsuarioId, accion, movimiento.MontoCentavos, ct)).Nivel != NivelPermiso.Permitido)
            faltas.Add("sin el permiso");
        if (string.IsNullOrWhiteSpace(movimiento.Motivo))
            faltas.Add("sin motivo");
        if (faltas.Count > 0)
            PorRevisar(turno.SucursalId, turno.CajaId, movimiento.UsuarioId, accion,
                $"La {(entrada ? "entrada" : "salida")} de efectivo de {AlertasTelegram.Dinero(movimiento.MontoCentavos)} de las "
                + $"{HoraMexico.ALocal(movimiento.FechaUtc):HH:mm}, hecha sin conexión: {string.Join(" y ", faltas)}", movimiento.MontoCentavos, null);
    }

    /// <summary>
    /// El corte del turno hecho sin conexión: su hora va entre la apertura del turno y ahora (si no, se toma la más cercana), y el de otro
    /// cajero lo hace quien tiene ese permiso. El PIN lo revisó la caja. Regresa la hora con que se cierra el turno.
    /// </summary>
    public async Task<DateTime> CorteAsync(Turno turno, CorteContingenciaDto corte, string cajero, CancellationToken ct = default)
    {
        var faltas = new List<string>();
        var fecha = corte.FechaUtc;
        if (fecha < turno.AbiertoUtc)
        {
            faltas.Add($"con la hora {HoraMexico.ALocal(fecha):dd/MM HH:mm}, antes de que se abriera el turno ({HoraMexico.ALocal(turno.AbiertoUtc):dd/MM HH:mm})");
            fecha = turno.AbiertoUtc;
        }
        else if (fecha > Ahora + RelojAdelantado)
        {
            faltas.Add($"con la hora {HoraMexico.ALocal(fecha):dd/MM HH:mm}, que todavía no llegaba");
            fecha = Ahora;
        }
        if (!await RegistroCaja.PuedeCortarAsync(new ServicioControl(db), turno, corte.RealizadoPorId, ct))
            faltas.Add("lo hizo quien no tiene «Hacer el corte del turno de otro»");
        if (faltas.Count > 0)
            PorRevisar(turno.SucursalId, turno.CajaId, corte.RealizadoPorId, AccionControlada.CorteZ,
                $"El corte del turno de {cajero}, hecho sin conexión: {string.Join(" y ", faltas)}", null, null);
        return fecha;
    }

    /// <summary>
    /// Un renglón de la bitácora que anotó la caja sin conexión (A9-02): se guarda como llegó, de la sucursal de la caja y con «subió sin
    /// conexión» al final. Queda «Por revisar», y ya no cuenta como lo que dice (un «Cerró el día» no cierra el día), lo que la caja no anota
    /// sin conexión (lo de administración, el cierre del día), una autorización que la caja no da o que dio quien no la puede dar, lo que
    /// pide un permiso que quien lo hizo no tiene, y lo que trae una hora que todavía no llegaba. Lo del cobro (con su venta) y las entradas
    /// y salidas se revisan con lo suyo (<see cref="VentaAsync"/>, <see cref="MovimientoAsync"/>). Si es de otro día y es algo para revisar,
    /// agrega además, sin guardar, el renglón del día que llega (<see cref="ElDiaQueLlega"/>).
    /// </summary>
    public async Task<Bitacora> RenglonAsync(BitacoraContingenciaDto b, Guid sucursalId, string detalle, CancellationToken ct = default)
    {
        var porque = b.Resultado switch
        {
            // Un intento que se negó no cambia nada.
            ResultadoBitacora.Negado => null,
            ResultadoBitacora.PorRevisar => "la caja no marca nada por revisar",
            _ when !LoQueAnotaLaCaja.Contains(b.Accion) => "la caja no anota eso sin conexión",
            _ when LoDelCobro.Contains(b.Accion) && b.VentaId is null => "lo del cobro llega con su venta y este no trae ninguna",
            ResultadoBitacora.Autorizado when !LoDelCobro.Contains(b.Accion) => "la caja no autoriza eso sin conexión",
            ResultadoBitacora.Autorizado when b.AutorizoId is not { } autorizo
                || await PermisosDeAsync(autorizo, ct) is not { } suyos
                || !Permisos.PuedeAutorizar(suyos, b.Accion, b.Accion == AccionControlada.Descuento ? null : b.MontoCentavos)
                => "la autorizó quien no la puede autorizar",
            ResultadoBitacora.Hecho when b.Accion is AccionControlada.CobrarSinTicket or AccionControlada.ConfigurarTienda
                && (b.UsuarioId is not { } quien || (await DecisionAsync(quien, b.Accion, null, ct)).Nivel != NivelPermiso.Permitido)
                => "lo hizo quien no tiene el permiso",
            _ => null,
        };
        if (porque is null && b.FechaUtc > Ahora + RelojAdelantado)
            porque = "trae una hora que todavía no llegaba";
        // Quien no es un usuario de la tienda no se guarda como tal (la base no lo dejaría): el renglón se queda, sin nombre.
        var usuario = b.UsuarioId;
        if (usuario is { } alguien && !await db.Usuarios.AnyAsync(u => u.Id == alguien, ct))
        {
            usuario = null;
            porque ??= "lo hizo alguien que no es un usuario de la tienda";
        }
        var renglon = new Bitacora
        {
            Id = b.Id, SucursalId = sucursalId, CajaId = b.CajaId, UsuarioId = usuario, Accion = b.Accion,
            Detalle = porque is null ? $"{detalle}{SubioSinConexion}" : $"{detalle} · por revisar: {porque}{SubioSinConexion}",
            MontoCentavos = b.MontoCentavos, VentaId = b.VentaId, AutorizoId = b.AutorizoId,
            Resultado = porque is null ? b.Resultado : ResultadoBitacora.PorRevisar, FechaUtc = b.FechaUtc, EnContingencia = true,
        };
        if (ElDiaQueLlega(renglon) is { } hoy)
            db.Bitacora.Add(hoy);
        return renglon;
    }

    /// <summary>
    /// Lo que la caja anotó otro día y llega hoy (revisión del #354, C5): el renglón de la caja se guarda con su hora, y «Para revisar hoy» y
    /// el «!» leen la bitácora por día. Si es algo para revisar (lo que queda «Por revisar», o lo que se junta ahí: un descuento, un
    /// eliminado, un precio cambiado…), el servicio agrega otro renglón igual con la hora en que llegó, que dice cuándo lo anotó la caja,
    /// para que salga hoy. Si es de hoy, no hace falta: ya sale. Lo negado no, porque no se hizo. Sin guardar: va con el de la caja.
    /// </summary>
    private Bitacora? ElDiaQueLlega(Bitacora renglon)
    {
        var ahora = Ahora;
        var anotado = HoraMexico.ALocal(renglon.FechaUtc);
        if (anotado.Date == HoraMexico.ALocal(ahora).Date || renglon.Resultado == ResultadoBitacora.Negado
            || ParaRevisar.De(renglon.Accion, renglon.Detalle, renglon.Resultado) is null)
            return null;
        return new Bitacora
        {
            SucursalId = renglon.SucursalId, CajaId = renglon.CajaId, UsuarioId = renglon.UsuarioId, Accion = renglon.Accion,
            Detalle = $"{renglon.Detalle[..^SubioSinConexion.Length]}{LoAnotoLaCaja}"
                + $"{anotado.ToString("dd/MM/yyyy 'a las' HH:mm", CultureInfo.InvariantCulture)}{SubioSinConexion}",
            MontoCentavos = renglon.MontoCentavos, VentaId = renglon.VentaId, AutorizoId = renglon.AutorizoId, Resultado = renglon.Resultado,
            FechaUtc = ahora, EnContingencia = true,
        };
    }

    /// <summary>
    /// Lo que falta para que valga lo hecho por <paramref name="usuarioId"/> sin conexión; vacío si vale: lo puede hacer solo, o pedía
    /// autorización y la trae de quien la puede dar.
    /// </summary>
    private async Task<string?> FaltaAsync(
        Guid usuarioId, AccionControlada accion, long? monto, IReadOnlyList<AutorizacionSinConexionDto>? autorizaciones, CancellationToken ct)
    {
        var decision = await DecisionAsync(usuarioId, accion, monto, ct);
        if (decision.Nivel == NivelPermiso.Permitido)
            return null;
        if (decision.Nivel == NivelPermiso.NoPermitido)
            return "sin el permiso";
        foreach (var autorizacion in autorizaciones?.Where(a => a.Accion == accion) ?? [])
            if (await PermisosDeAsync(autorizacion.AutorizoId, ct) is { } suyos && Permisos.PuedeAutorizar(suyos, accion, monto))
                return null;
        return autorizaciones?.Any(a => a.Accion == accion) == true ? "con la autorización de quien no lo puede autorizar" : "sin autorización";
    }

    /// <summary>Lo que dicen los permisos del usuario; «No» si no es un usuario de la tienda.</summary>
    private async Task<DecisionPermiso> DecisionAsync(Guid usuarioId, AccionControlada accion, long? monto, CancellationToken ct) =>
        await PermisosDeAsync(usuarioId, ct) is { } permisos
            ? Permisos.Evaluar(permisos, accion, monto)
            : new DecisionPermiso(NivelPermiso.NoPermitido, PideMotivo: false);

    /// <summary>Los permisos de quien lo hizo o lo autorizó, una vez por revisión. Vacío si no es un usuario de la tienda.</summary>
    private async Task<PermisosDeUsuario?> PermisosDeAsync(Guid usuarioId, CancellationToken ct)
    {
        if (_permisos.TryGetValue(usuarioId, out var guardados))
            return guardados;
        var permisos = await db.Usuarios.AnyAsync(u => u.Id == usuarioId, ct) ? await new ServicioControl(db).PermisosAsync(usuarioId, ct) : null;
        _permisos[usuarioId] = permisos;
        return permisos;
    }

    /// <summary>El renglón «Por revisar»: con la hora en que llegó, para que se vea el día que se revisa.</summary>
    private void PorRevisar(Guid sucursalId, Guid cajaId, Guid? usuarioId, AccionControlada accion, string detalle, long? monto, Guid? ventaId) =>
        db.Bitacora.Add(new Bitacora
        {
            SucursalId = sucursalId, CajaId = cajaId, Accion = accion, Detalle = detalle + SubioSinConexion,
            // Quien no es un usuario de la tienda (ya se revisaron sus permisos) no se guarda como tal: la base no lo dejaría.
            UsuarioId = usuarioId is { } quien && _permisos.TryGetValue(quien, out var suyos) && suyos is null ? null : usuarioId,
            MontoCentavos = monto, VentaId = ventaId, Resultado = ResultadoBitacora.PorRevisar, FechaUtc = Ahora, EnContingencia = true,
        });
}
