using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Clientes;
using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Control;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>Quien decidió algo sin conexión con la copia (lo hizo o lo autorizó) y las acciones con permiso que decidió.</summary>
/// <param name="Acciones">Vacías si solo cuenta su usuario (el PIN con que entró: abrir el turno, un abono).</param>
public sealed record QuienDecidio(Guid UsuarioId, IReadOnlyCollection<AccionControlada> Acciones);

/// <summary>Con qué copia se decidió lo que subió con la bandeja (<see cref="CopiaViejaEnLaBandeja"/>).</summary>
public enum CopiaDeLoQueSubio
{
    /// <summary>No dice su versión: una caja de antes, o lo que ya estaba en su bandeja al actualizarla. No deja nada.</summary>
    SinVersion,

    /// <summary>
    /// Dice una versión más nueva que la de esta base: es la copia de otra base (de antes de restaurar un respaldo más viejo). Se toma como
    /// <see cref="SinVersion"/>.
    /// </summary>
    DeOtraBase,

    /// <summary>Nadie de los que decidieron cambió después de esa copia.</summary>
    AlDia,

    /// <summary>Alguien cambió después de esa copia: queda «Por revisar» (un renglón por turno y persona).</summary>
    Vieja,
}

/// <summary>
/// Lo decidido sin conexión con una copia vieja (auditoría 2, 2G, A9-06; docs/propuestas/sesion-y-tls.md, «La copia firmada»). Cada cosa que
/// sube con la bandeja dice con qué versión de la copia se decidió (<see cref="TurnoContingenciaDto.CopiaVersion"/> y las demás). Si quien lo
/// hizo, o quien lo autorizó, cambió después de esa versión, queda «Por revisar»: su usuario (el PIN, si está activo, su rol, su nombre, su
/// sucursal), su permiso de esa acción o el de por omisión de esa acción, o la regla de esa acción para su rol (en su sucursal, en la de la
/// caja o en todas).
/// <para>
/// Solo decide la versión (<see cref="IVersionado.Version"/>, que sube con <see cref="Secuencia.Catalogo"/> solo con lo que lleva la copia): no la
/// hora de la última escritura (<see cref="IVersionado.ModificadoUtc"/>), que también cambia con un PIN mal tecleado o con el freno por cuenta.
/// Así falla hacia marcar: un cambio después de lo hecho pero antes de que suba también marca. Un permiso que se quitó no deja renglón con
/// versión y no se cuenta aquí: lo ve la revisión de 2B (<see cref="RevisionDeLaBandeja"/>), que revisa con los permisos de hoy.
/// </para>
/// <para>
/// Lo que llega sin versión no deja nada (<see cref="CopiaDeLoQueSubio.SinVersion"/>): no se sabe con qué copia se decidió, y «sin saber» no es
/// «vieja»; el servicio solo lo cuenta en su registro. Así el día de la instalación «Para revisar hoy» y el «!» no se llenan. Una versión más
/// nueva que la de esta base es de otra (<see cref="CopiaDeLoQueSubio.DeOtraBase"/>), y se toma igual.
/// </para>
/// <para>
/// Un renglón por turno y por persona, sin cuentas (la bitácora solo se agrega: el renglón no se puede cambiar cuando llega otra cosa del
/// mismo turno). Lo amarra su llave: sale de su turno y de la persona, siempre la misma (<see cref="IdDelRenglon"/>). Va con
/// <see cref="AccionControlada.CorteZ"/>, que ya va con el turno y no pide un permiso nuevo, y sin monto: no es un corte, y lo dice al empezar.
/// Se escribe después de guardar lo que subió, aparte: si dos subidas lo escriben a la vez, la segunda lo encuentra y sigue.
/// </para>
/// </summary>
public sealed class CopiaViejaEnLaBandeja(PosDbContext db)
{
    /// <summary>Así empieza el renglón: en la bitácora se ve como «Hacer el corte del turno de otro», y no lo es.</summary>
    public const string Inicio = "Copia vieja (no es un corte): ";

    private DateTime Ahora => db.Reloj.GetUtcNow().UtcDateTime;

    /// <summary>Abrir el turno sin conexión: quien entró con su PIN de la copia.</summary>
    public Task<CopiaDeLoQueSubio> TurnoAsync(Turno turno, TurnoContingenciaDto t, CancellationToken ct = default) =>
        RevisarAsync(turno.SucursalId, turno.CajaId, turno.Id, t.CopiaVersion, [new QuienDecidio(t.CajeroId, [])], ct);

    /// <summary>
    /// Una venta cobrada sin conexión: quien la cobró, con las acciones que revisa 2B en ella (<see cref="RevisionDeLaBandeja.VentaAsync"/>: el
    /// precio cambiado, el descuento, debajo del costo, el artículo común y lo fiado de más), y quien autorizó cada cosa, con la suya.
    /// </summary>
    public Task<CopiaDeLoQueSubio> VentaAsync(Venta venta, VentaContingenciaDto v, CancellationToken ct = default)
    {
        var acciones = new HashSet<AccionControlada>();
        if (venta.Lineas.Any(l => l.PrecioCambiado))
            acciones.Add(AccionControlada.CambiarPrecio);
        if (venta.DescuentoCentavos > 0)
            acciones.Add(AccionControlada.Descuento);
        // Debajo del costo solo queda con un precio cambiado o un descuento (la copia no sabe el costo: lo revisa 2B).
        if (acciones.Count > 0)
            acciones.Add(AccionControlada.VenderBajoCosto);
        if (RevisionDeLaVenta.De(v).Comunes.Count > 0)
            acciones.Add(AccionControlada.ArticuloComun);
        if (v.ExcesoAutorizadoCentavos > 0)
            acciones.Add(AccionControlada.ExcederLimiteCredito);
        List<QuienDecidio> quienes = [new(v.CajeroId, acciones)];
        quienes.AddRange((v.Autorizaciones ?? []).Select(a => new QuienDecidio(a.AutorizoId, [a.Accion])));
        return RevisarAsync(venta.SucursalId, venta.CajaId, venta.TurnoId, v.CopiaVersion, quienes, ct);
    }

    /// <summary>Una entrada o salida de efectivo: quien la hizo, con ese permiso.</summary>
    public Task<CopiaDeLoQueSubio> MovimientoAsync(Turno turno, MovimientoContingenciaDto m, CancellationToken ct = default) =>
        RevisarAsync(turno.SucursalId, turno.CajaId, turno.Id, m.CopiaVersion,
            [new QuienDecidio(m.UsuarioId, [m.Tipo == TipoMovimientoCaja.Entrada ? AccionControlada.EntradaEfectivo : AccionControlada.SalidaEfectivo])], ct);

    /// <summary>Un abono: quien lo cobró, con el PIN con que entró.</summary>
    public Task<CopiaDeLoQueSubio> AbonoAsync(Abono abono, AbonoContingenciaDto a, CancellationToken ct = default) =>
        RevisarAsync(abono.SucursalId, abono.CajaId, abono.TurnoId, a.CopiaVersion, [new QuienDecidio(a.UsuarioId, [])], ct);

    /// <summary>El corte del turno: quien lo hizo, y si no es el cajero del turno, con «Hacer el corte del turno de otro».</summary>
    public Task<CopiaDeLoQueSubio> CorteAsync(Turno turno, CorteContingenciaDto c, CancellationToken ct = default) =>
        RevisarAsync(turno.SucursalId, turno.CajaId, turno.Id, c.CopiaVersion,
            [new QuienDecidio(c.RealizadoPorId, c.RealizadoPorId == turno.CajeroId ? [] : [AccionControlada.CorteZ])], ct);

    /// <summary>
    /// Un renglón de la bitácora que anotó la caja: quien lo hizo y, si lo autorizó alguien, quien lo autorizó, con esa acción. Lo negado no
    /// cambió nada. Va al turno de su venta o, sin ella, al de la caja abierto a esa hora; sin ninguno, a la caja y al día.
    /// </summary>
    public async Task<CopiaDeLoQueSubio> RenglonAsync(BitacoraContingenciaDto b, Guid sucursalId, Guid cajaId, CancellationToken ct = default)
    {
        if (b.CopiaVersion is null || b.Resultado == ResultadoBitacora.Negado)
            return await RevisarAsync(sucursalId, cajaId, null, b.CopiaVersion, [], ct, b.FechaUtc);
        var quienes = new List<QuienDecidio>();
        if (b.UsuarioId is { } quien)
            quienes.Add(new QuienDecidio(quien, [b.Accion]));
        if (b.Resultado == ResultadoBitacora.Autorizado && b.AutorizoId is { } autorizo)
            quienes.Add(new QuienDecidio(autorizo, [b.Accion]));
        return await RevisarAsync(sucursalId, cajaId, await TurnoDelRenglonAsync(db, b, cajaId, ct), b.CopiaVersion, quienes, ct, b.FechaUtc);
    }

    /// <summary>
    /// El turno de un renglón que anotó la caja sin conexión: el de su venta o, sin ella, el de la caja abierto a esa hora (con el reloj de la
    /// caja); vacío si no hay ninguno.
    /// </summary>
    public static async Task<Guid?> TurnoDelRenglonAsync(PosDbContext db, BitacoraContingenciaDto b, Guid cajaId, CancellationToken ct = default)
    {
        var turno = b.VentaId is { } ventaId
            ? await db.Ventas.AsNoTracking().Where(v => v.Id == ventaId && v.CajaId == cajaId).Select(v => (Guid?)v.TurnoId).FirstOrDefaultAsync(ct)
            : null;
        return turno ?? await db.Turnos.AsNoTracking()
            .Where(t => t.CajaId == cajaId && t.AbiertoUtc <= b.FechaUtc && (t.CerradoUtc == null || t.CerradoUtc >= b.FechaUtc))
            .OrderByDescending(t => t.AbiertoUtc).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
    }

    /// <param name="cuandoUtc">Sin turno: la hora de lo hecho, para el día con que se amarra el renglón.</param>
    private async Task<CopiaDeLoQueSubio> RevisarAsync(
        Guid sucursalId, Guid cajaId, Guid? turnoId, long? copiaVersion, IReadOnlyList<QuienDecidio> quienes, CancellationToken ct, DateTime? cuandoUtc = null)
    {
        if (copiaVersion is not { } version)
            return CopiaDeLoQueSubio.SinVersion;
        // Una versión que esta base todavía no da es de otra base: la de antes de restaurar un respaldo más viejo (la base de la copia
        // cambia cada vez que arranca el servicio, así que no sirve para saberlo). No se sabe con qué copia de esta se decidió.
        var actual = await db.Secuencias.AsNoTracking().Where(s => s.Nombre == Secuencia.Catalogo).Select(s => (long?)s.Valor).FirstOrDefaultAsync(ct) ?? 0;
        if (version > actual)
            return CopiaDeLoQueSubio.DeOtraBase;
        var resultado = CopiaDeLoQueSubio.AlDia;
        foreach (var persona in quienes.GroupBy(q => q.UsuarioId))
        {
            var acciones = persona.SelectMany(p => p.Acciones).Distinct().ToList();
            if (!await CambioDespuesAsync(persona.Key, acciones, sucursalId, version, ct))
                continue;
            resultado = CopiaDeLoQueSubio.Vieja;
            await AnotarAsync(sucursalId, cajaId, turnoId, persona.Key, cuandoUtc ?? Ahora, ct);
        }
        return resultado;
    }

    /// <summary>
    /// Si la persona cambió después de esa versión de la copia: su usuario, su permiso de esas acciones o el de por omisión, o la regla de esas
    /// acciones para su rol. Quien no es un usuario de la tienda no tiene nada que comparar (eso lo dice 2B).
    /// </summary>
    private async Task<bool> CambioDespuesAsync(Guid usuarioId, List<AccionControlada> acciones, Guid sucursalId, long version, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => new { u.Version, u.Rol, u.SucursalId }).FirstOrDefaultAsync(ct);
        if (usuario is null)
            return false;
        if (usuario.Version > version)
            return true;
        if (acciones.Count == 0)
            return false;
        return await db.PermisosUsuario.AsNoTracking()
                   .AnyAsync(p => (p.UsuarioId == usuarioId || p.UsuarioId == null) && acciones.Contains(p.Accion) && p.Version > version, ct)
               || await db.ReglasPermiso.AsNoTracking()
                   .AnyAsync(r => r.Rol == usuario.Rol && acciones.Contains(r.Accion) && r.Version > version
                       && (r.SucursalId == null || r.SucursalId == sucursalId || r.SucursalId == usuario.SucursalId), ct);
    }

    /// <summary>
    /// El renglón de esa persona en ese turno, si no está: su llave es siempre la misma (<see cref="IdDelRenglon"/>), así que dos subidas a la
    /// vez no lo repiten; si la otra lo guardó primero, esta lo encuentra y sigue. Guarda aparte de lo que subió (que ya se guardó).
    /// </summary>
    private async Task AnotarAsync(Guid sucursalId, Guid cajaId, Guid? turnoId, Guid usuarioId, DateTime cuandoUtc, CancellationToken ct)
    {
        var dia = DateOnly.FromDateTime(HoraMexico.ALocal(cuandoUtc));
        var id = IdDelRenglon(turnoId, cajaId, dia, usuarioId);
        if (await db.Bitacora.AsNoTracking().AnyAsync(b => b.Id == id, ct))
            return;
        var renglon = new Bitacora
        {
            Id = id, SucursalId = sucursalId, CajaId = cajaId, UsuarioId = usuarioId, Accion = AccionControlada.CorteZ,
            Detalle = await TextoAsync(cajaId, turnoId, usuarioId, dia, ct) + RevisionDeLaBandeja.SubioSinConexion,
            Resultado = ResultadoBitacora.PorRevisar, FechaUtc = Ahora, EnContingencia = true,
        };
        await MarcaDeUnaVez.GuardarAsync(db, renglon, null, ct);
    }

    /// <summary>Sin cuentas (el renglón no cambia): quién, en qué turno o en qué caja y día, y qué fue.</summary>
    private async Task<string> TextoAsync(Guid cajaId, Guid? turnoId, Guid usuarioId, DateOnly dia, CancellationToken ct)
    {
        var persona = await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId).Select(u => u.Nombre).FirstOrDefaultAsync(ct) ?? "—";
        var caja = await db.Cajas.AsNoTracking().Where(c => c.Id == cajaId).Select(c => c.Nombre).FirstOrDefaultAsync(ct) ?? "caja";
        string donde;
        if (turnoId is { } id && await db.Turnos.AsNoTracking().Where(t => t.Id == id).Select(t => new { t.CajeroId, t.AbiertoUtc }).FirstOrDefaultAsync(ct) is { } turno)
        {
            var cajero = await db.Usuarios.AsNoTracking().Where(u => u.Id == turno.CajeroId).Select(u => u.Nombre).FirstOrDefaultAsync(ct) ?? "—";
            donde = $"en el turno de {cajero} en la {caja} (abierto el "
                + $"{HoraMexico.ALocal(turno.AbiertoUtc).ToString("dd/MM 'a las' HH:mm", CultureInfo.InvariantCulture)})";
        }
        else
            donde = $"en la {caja} el {dia.ToString("dd/MM", CultureInfo.InvariantCulture)}";
        return $"{Inicio}{persona} hizo o autorizó algo sin conexión {donde} con una copia de antes de un cambio en su usuario o sus permisos.";
    }

    /// <summary>
    /// La llave del renglón de esa persona en ese turno (o, sin turno, en esa caja y ese día): la misma cada vez que se calcula, así que la
    /// base no deja que haya dos.
    /// </summary>
    public static Guid IdDelRenglon(Guid? turnoId, Guid cajaId, DateOnly dia, Guid usuarioId) =>
        MarcaDeUnaVez.Id(turnoId is { } turno
            ? $"copia-vieja:turno:{turno:N}:{usuarioId:N}"
            : $"copia-vieja:caja:{cajaId:N}:{dia.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}:{usuarioId:N}");
}

/// <summary>
/// Un renglón de la bitácora que se escribe una sola vez por su llave (auditoría 2, 2G): la marca de la copia vieja
/// (<see cref="CopiaViejaEnLaBandeja"/>) y la de la bandeja con la caja principal a la vista. Su llave sale de lo que amarra (el turno, la
/// persona), así que dos subidas a la vez no pueden dejar dos: la base rechaza la segunda, que lo encuentra ya guardado y sigue.
/// </summary>
public static class MarcaDeUnaVez
{
    /// <summary>Una llave que siempre sale igual del mismo texto (SHA-256, como los avisos calculados).</summary>
    public static Guid Id(string clave) => new(SHA256.HashData(Encoding.UTF8.GetBytes(clave)).AsSpan(0, 16));

    /// <summary>
    /// Lo guarda (con su detalle, si lleva) si no está. Si otra subida lo guardó a la vez (la base rechaza la llave repetida), lo suelta y
    /// sigue: no detiene lo que subió. Dice si lo guardó esta vez. Quien llama no tiene nada más pendiente de guardar.
    /// </summary>
    public static async Task<bool> GuardarAsync(PosDbContext db, Bitacora renglon, DetalleBitacora? detalle, CancellationToken ct = default)
    {
        if (await db.Bitacora.AsNoTracking().AnyAsync(b => b.Id == renglon.Id, ct))
            return false;
        db.Bitacora.Add(renglon);
        if (detalle is not null)
            db.DetallesBitacora.Add(detalle);
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            db.Entry(renglon).State = EntityState.Detached;
            if (detalle is not null)
                db.Entry(detalle).State = EntityState.Detached;
            // Lo que se agregó junto (el aviso de Telegram de la bitácora, si lo hubiera) tampoco se queda.
            foreach (var otro in db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList())
                otro.State = EntityState.Detached;
            if (await db.Bitacora.AsNoTracking().AnyAsync(b => b.Id == renglon.Id, ct))
                return false;
            throw;
        }
    }
}
