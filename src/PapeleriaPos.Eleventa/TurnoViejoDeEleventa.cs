using System.Globalization;
using FirebirdSql.Data.FirebirdClient;

namespace PapeleriaPos.Eleventa;

/// <summary>El turno que una caja de eleventa tiene abierto, como lo enseña <c>cerrar-turno-eleventa</c> antes de cerrarlo.</summary>
/// <param name="Caja"><c>CAJAS.NOMBRE</c>.</param>
/// <param name="UltimoIngreso"><c>CAJAS.ULTIMO_INGRESO</c>: la última vez que eleventa entró a esa caja.</param>
/// <param name="TurnoId"><c>TURNOS.ID</c> del abierto; vacío si la caja no tiene turno abierto.</param>
/// <param name="Cajero">De quién es (<c>USUARIOS</c>).</param>
/// <param name="Ventas">Los tickets cobrados en él (<c>VENTATICKETS</c>), no el contador del turno.</param>
/// <param name="Vendido"><c>TURNOS.ACUMULADO_VENTAS</c>.</param>
/// <param name="ArticulosSinCobrar">Lo que hay escaneado en sus tickets abiertos: se borra al cerrar.</param>
public sealed record TurnoViejo(
    int CajaId, string Caja, DateTime? UltimoIngreso, int? TurnoId, DateTime? Inicio, int? CajeroId, string? Cajero, int Ventas, decimal Vendido, int ArticulosSinCobrar);

/// <summary>
/// Cerrar el turno que quedó abierto en una caja de eleventa que nadie usa (<c>cerrar-turno-eleventa</c>, 2026-11-28): la caja que se
/// elige para el turno propio de la caja nueva (<see cref="TurnoPropioEnEleventa"/>) no puede traer un turno ajeno abierto, o el puente
/// no le escribe. Lo cierra como lo cierra eleventa (<c>EnvioEleventa.CerrarTurnoAsync</c>), sin diferencia. Nunca una caja a la que
/// eleventa entró hoy: puede estar abierto ahí, y cerrarle el turno le borra lo que tenga escaneado.
/// </summary>
public static class TurnoViejoDeEleventa
{
    /// <summary>La caja y su turno abierto; vacío si eleventa no tiene esa caja.</summary>
    public static async Task<TurnoViejo?> VerAsync(FbConnection c, int caja, CancellationToken ct = default)
    {
        await using var tx = await c.BeginTransactionAsync(new FbTransactionOptions
        {
            TransactionBehavior = FbTransactionBehavior.Read | FbTransactionBehavior.Concurrency | FbTransactionBehavior.NoWait,
        }, ct);
        async Task<object?[]?> FilaAsync(string texto, int id)
        {
            await using var comando = new FbCommand(texto, c, tx);
            comando.Parameters.AddWithValue("id", id);
            await using var lector = await comando.ExecuteReaderAsync(ct);
            if (!await lector.ReadAsync(ct))
                return null;
            var fila = new object?[lector.FieldCount];
            for (var i = 0; i < fila.Length; i++)
                fila[i] = lector.IsDBNull(i) ? null : lector.GetValue(i);
            return fila;
        }

        if (await FilaAsync("SELECT NOMBRE, ULTIMO_INGRESO FROM CAJAS WHERE ID = @id", caja) is not { } deLaCaja)
        {
            await tx.CommitAsync(ct);
            return null;
        }
        var nombre = (deLaCaja[0] as string)?.Trim() ?? "";
        var turno = await FilaAsync("""
            SELECT FIRST 1 t.ID, t.INICIO_EN, t.ID_CAJERO, u.NOMBRE_COMPLETO, u.USUARIO, t.ACUMULADO_VENTAS
            FROM TURNOS t LEFT JOIN USUARIOS u ON u.ID = t.ID_CAJERO
            WHERE t.ID_CAJA = @id AND t.TERMINO_EN IS NULL ORDER BY t.ID DESC
            """, caja);
        if (turno is null)
        {
            await tx.CommitAsync(ct);
            return new TurnoViejo(caja, nombre, deLaCaja[1] as DateTime?, null, null, null, null, 0, 0, 0);
        }
        var id = Convert.ToInt32(turno[0], CultureInfo.InvariantCulture);
        var ventas = await FilaAsync("SELECT COUNT(*) FROM VENTATICKETS WHERE TURNO_ID = @id AND PAGADO_EN IS NOT NULL", id);
        var sinCobrar = await FilaAsync(
            "SELECT COUNT(*) FROM VENTATICKETS_ARTICULOS a JOIN VENTATICKETS v ON v.ID = a.TICKET_ID WHERE v.TURNO_ID = @id AND v.ESTA_ABIERTO = 't'", id);
        await tx.CommitAsync(ct);
        var cajero = turno[3] is string completo && completo.Trim().Length > 0 ? completo.Trim() : (turno[4] as string)?.Trim();
        return new TurnoViejo(caja, nombre, deLaCaja[1] as DateTime?, id, (DateTime)turno[1]!,
            turno[2] is null ? null : Convert.ToInt32(turno[2], CultureInfo.InvariantCulture), cajero,
            Convert.ToInt32(ventas![0], CultureInfo.InvariantCulture), turno[5] is null ? 0 : Convert.ToDecimal(turno[5], CultureInfo.InvariantCulture),
            Convert.ToInt32(sinCobrar![0], CultureInfo.InvariantCulture));
    }

    /// <summary>Por qué no se cierra; vacío si se puede. Nunca el de una caja a la que eleventa entró hoy.</summary>
    public static string? PorQueNo(TurnoViejo? visto, int caja, DateTime ahoraLocal) => visto switch
    {
        null => $"Eleventa no tiene la caja {caja.ToString(CultureInfo.InvariantCulture)}.",
        { TurnoId: null } => $"La caja {visto.CajaId.ToString(CultureInfo.InvariantCulture)} («{visto.Caja}») no tiene ningún turno abierto: no hay nada que cerrar.",
        { UltimoIngreso: { } ingreso } when ingreso.Date >= ahoraLocal.Date =>
            $"A la caja {visto.CajaId.ToString(CultureInfo.InvariantCulture)} («{visto.Caja}») entraron hoy en eleventa ({ingreso:dd/MM HH:mm}): eleventa puede estar abierto "
            + "ahí, y cerrarle el turno le borraría lo que tenga escaneado. No se cierra. Si es la caja de un eleventa en uso, su turno se cierra con su corte, en eleventa.",
        _ => null,
    };

    /// <summary>Lo que hay que escribir para confirmarlo: «CERRAR 4».</summary>
    public static string Confirmacion(int caja) => $"CERRAR {caja.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Lo cierra, como lo cierra eleventa y sin diferencia. Se vuelve a ver justo antes, en la misma conexión: si ya no es el turno que
    /// se enseñó (o entraron a la caja mientras tanto), no se cierra.
    /// </summary>
    public static async Task<CierreEnEleventa> CerrarAsync(FbConnection c, TurnoViejo visto, DateTime ahoraLocal, CancellationToken ct = default)
    {
        var ahora = await VerAsync(c, visto.CajaId, ct);
        if (PorQueNo(ahora, visto.CajaId, ahoraLocal) is { } porque)
            throw new InvalidOperationException(porque);
        if (ahora!.TurnoId != visto.TurnoId || ahora.UltimoIngreso != visto.UltimoIngreso)
            throw new InvalidOperationException("El turno abierto de esa caja cambió mientras tanto: no se cerró nada. Vuelve a correrlo y revisa lo que enseña.");
        return await EnvioEleventa.CerrarTurnoAsync(c, new CajaEnEleventa(visto.CajaId, visto.CajeroId ?? 0), ahoraLocal, 0, ct);
    }
}
