using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PapeleriaPos.Impresiones;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Datos;

/// <summary>
/// El número del día de las impresiones (paso 3b de la 6.1, revisión del 2026-11-30): el nombre del documento del cliente no
/// sube al central (<see cref="LoQueSubeAlCentral"/>), y en su lugar va «Impresión N». N es el consecutivo del día (hora de
/// México) en la sucursal, se fija al registrar la fila, en el mismo guardado y con el candado de escritura, y ya no cambia:
/// una impresión que llega tarde toma el que sigue aunque su hora sea anterior. Quien lee el lote (paso 5) y el cuadre (paso 6)
/// usan el guardado, nunca lo recalculan.
/// <list type="bullet">
/// <item>Los trabajos de impresión (<see cref="TrabajoImpresion"/>): contador <c>impresion:{sucursal}:{aaaammdd}</c>, por el día de
/// <see cref="TrabajoImpresion.ImpresoUtc"/>.</item>
/// <item>Los de Control Print, del historial (<see cref="TrabajoHistorialControlPrint"/>) y cobrados
/// (<see cref="TrabajoControlPrintCobrado"/>): son el mismo trabajo de Control Print (su número y su hora), así que llevan el
/// mismo N. El primero que lo registra toma el siguiente de <c>controlprint:{sucursal}:{aaaammdd}</c> (día de
/// <c>DetectadoUtc</c>) y el otro lo copia. Contador aparte del de los trabajos: Control Print y el agente de las cajas pueden
/// ver la misma impresión.</item>
/// <item>Las cotizaciones (<see cref="CotizacionImpresion"/>): «Cotización N», contador <c>cotizacion:{sucursal}:{aaaammdd}</c>,
/// por el día de <see cref="CotizacionImpresion.CreadaUtc"/>.</item>
/// </list>
/// Las filas de antes de la migración <c>NumeroDelDia</c> lo recibieron una sola vez, en orden de hora y luego de llave.
/// <para>Para el central (revisión del PR #286): el día del contador se guarda con el número (<c>DiaDelNumero</c>) y no se recalcula
/// de la hora; cada contador se nombra por su tipo (<see cref="Impresion"/>, <see cref="ControlPrint"/>, <see cref="Cotizacion"/>); y
/// puede haber huecos (una tarjeta que se borra al encogerse, un guardado que falla después de numerar), así que el cuadre no
/// supone números seguidos.</para>
/// </summary>
public static class NumeroDelDia
{
    /// <summary>Cómo se llama en el central una impresión: «Impresión 3».</summary>
    public static string Impresion(int numero) => $"Impresión {numero}";

    /// <summary>Cómo se llama en el central una cotización: «Cotización 3».</summary>
    public static string Cotizacion(int numero) => $"Cotización {numero}";

    /// <summary>
    /// Cómo se llama en el central un trabajo de Control Print: «Control Print 3». Su contador va aparte del de las cajas, así que no
    /// se llama «Impresión N»: el mismo día hay una «Impresión 3» y un «Control Print 3». Tampoco es el «#1234» de la línea de la
    /// venta, que es el número de Control Print (revisión del PR #286).
    /// </summary>
    public static string ControlPrint(int numero) => $"Control Print {numero}";

    /// <summary>El contador de un día: <c>{tipo}:{sucursal}:{aaaammdd}</c>, con el día de México.</summary>
    public static string Contador(string tipo, Guid sucursalId, DateTime utc) => $"{tipo}:{sucursalId}:{Dia(utc):yyyyMMdd}";

    /// <summary>
    /// El día (hora de México) del contador: se guarda con el número (<c>DiaDelNumero</c>), y el central lo lee de ahí en vez de
    /// recalcularlo de la hora.
    /// </summary>
    public static DateOnly Dia(DateTime utc) => DateOnly.FromDateTime(HoraMexico.ALocal(utc));

    /// <summary>Una fila nueva sin número: a qué contador le toca y, si es de Control Print, su trabajo allá.</summary>
    internal sealed record PorNumerar(EntityEntry Entrada, string Contador, DateOnly Dia, Guid SucursalId, long? TrabajoControlPrint);

    /// <summary>
    /// Un trabajo de Control Print: su número allá y su contador (sucursal y día). Con el día, porque un Control Print que se
    /// reinstala vuelve a empezar los números.
    /// </summary>
    internal readonly record struct TrabajoDeControlPrint(string Contador, long Trabajo);

    /// <summary>
    /// Las filas sin número (las de antes de la migración <c>NumeroDelDia</c>, o alguna escrita sin EF) lo reciben una sola vez,
    /// con la misma regla que las nuevas: el siguiente de su contador, en orden de su hora y luego de su llave. Con los
    /// contadores vacíos (la primera vez) es el orden del día. Ya numeradas, nada las vuelve a tocar. Va al preparar la base,
    /// después de migrar. Devuelve cuántas numeró.
    /// </summary>
    public static async Task<int> NumerarLasQueFaltanAsync(PosDbContext db, CancellationToken ct = default)
    {
        // Primero sin candado: casi siempre no falta ninguna y el arranque no aparta la base para escribir.
        if (!await FaltaAlgunaAsync(db, ct))
            return 0;

        // Ya con el candado de escritura (SQLite: BEGIN IMMEDIATE), se vuelve a leer: si el servicio y Herramientas numeran a la
        // vez, el segundo espera y ve lo que dejó el primero, en vez de numerar otra vez las mismas filas.
        await using var transaccion = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        // Sin día: las que no tienen número, y las que lo recibieron antes de que el día se guardara (migración DiaDelNumero).
        var trabajos = await db.Set<TrabajoImpresion>().Where(t => t.DiaDelNumero == null)
            .Select(t => new Falta(t.Id, t.SucursalId, t.ImpresoUtc, null, t.NumeroDelDia)).ToListAsync(ct);
        var historial = await db.Set<TrabajoHistorialControlPrint>().Where(t => t.DiaDelNumero == null)
            .Select(t => new Falta(t.Id, t.SucursalId, t.DetectadoUtc, t.TrabajoId, t.NumeroDelDia)).ToListAsync(ct);
        var cobrados = await db.Set<TrabajoControlPrintCobrado>().Where(t => t.DiaDelNumero == null)
            .Select(t => new Falta(t.Id, t.SucursalId, t.DetectadoUtc, t.TrabajoId, t.NumeroDelDia)).ToListAsync(ct);
        var cotizaciones = await db.Set<CotizacionImpresion>().Where(t => t.DiaDelNumero == null)
            .Select(t => new Falta(t.Id, t.SucursalId, t.CreadaUtc, null, t.NumeroDelDia)).ToListAsync(ct);
        if (trabajos.Count + historial.Count + cobrados.Count + cotizaciones.Count == 0)
            return 0;

        var deControlPrint = historial.Concat(cobrados).Where(f => f.Numero is null).Select(f => (f.SucursalId, f.TrabajoControlPrint!.Value))
            .Distinct().ToList();
        var conocidos = deControlPrint.Count > 0 ? await YaNumeradosAsync(db, deControlPrint, ct) : [];

        async Task Numerar<T>(List<Falta> faltan, string tipo) where T : class
        {
            // En orden de hora y luego de llave como la guarda la base (el Guid en mayúsculas).
            foreach (var f in faltan.OrderBy(f => f.Utc).ThenBy(f => f.Id.ToString().ToUpperInvariant(), StringComparer.Ordinal))
            {
                var dia = Dia(f.Utc);
                if (f.Numero is not null)
                {
                    // Ya tenía número (de antes de guardar el día): solo su día, el mismo con el que se numeró.
                    await db.Set<T>().Where(t => EF.Property<Guid>(t, "Id") == f.Id && EF.Property<DateOnly?>(t, nameof(TrabajoImpresion.DiaDelNumero)) == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(t => EF.Property<DateOnly?>(t, nameof(TrabajoImpresion.DiaDelNumero)), dia), ct);
                    continue;
                }
                var contador = Contador(tipo, f.SucursalId, f.Utc);
                int numero;
                if (f.TrabajoControlPrint is { } trabajo && conocidos.TryGetValue(new(contador, trabajo), out var conocido))
                    numero = conocido;
                else
                {
                    numero = checked((int)await db.SubirContadorAsync(contador, ct));
                    if (f.TrabajoControlPrint is { } nuevo)
                        conocidos[new(contador, nuevo)] = numero;
                }
                // Solo si sigue sin número: lo leído arriba ya fue con el candado, esto es para no pisar nunca uno puesto.
                await db.Set<T>().Where(t => EF.Property<Guid>(t, "Id") == f.Id && EF.Property<int?>(t, nameof(TrabajoImpresion.NumeroDelDia)) == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => EF.Property<int?>(t, nameof(TrabajoImpresion.NumeroDelDia)), numero)
                        .SetProperty(t => EF.Property<DateOnly?>(t, nameof(TrabajoImpresion.DiaDelNumero)), dia), ct);
            }
        }

        await Numerar<TrabajoImpresion>(trabajos, "impresion");
        // El historial antes que lo cobrado: el cobro de un trabajo que está en el historial copia su número.
        await Numerar<TrabajoHistorialControlPrint>(historial, "controlprint");
        await Numerar<TrabajoControlPrintCobrado>(cobrados, "controlprint");
        await Numerar<CotizacionImpresion>(cotizaciones, "cotizacion");
        if (transaccion is not null)
            await transaccion.CommitAsync(ct);
        return trabajos.Count + historial.Count + cobrados.Count + cotizaciones.Count;
    }

    /// <summary>
    /// Si alguna de las cuatro tablas tiene filas sin día (y así sin número), con el índice parcial de cada una (<c>IX_…_SinNumero</c>):
    /// sin recorrer la tabla en cada arranque.
    /// </summary>
    private static async Task<bool> FaltaAlgunaAsync(PosDbContext db, CancellationToken ct) =>
        await db.Set<TrabajoImpresion>().AnyAsync(t => t.DiaDelNumero == null, ct)
        || await db.Set<TrabajoHistorialControlPrint>().AnyAsync(t => t.DiaDelNumero == null, ct)
        || await db.Set<TrabajoControlPrintCobrado>().AnyAsync(t => t.DiaDelNumero == null, ct)
        || await db.Set<CotizacionImpresion>().AnyAsync(t => t.DiaDelNumero == null, ct);

    private sealed record Falta(Guid Id, Guid SucursalId, DateTime Utc, long? TrabajoControlPrint, int? Numero);

    /// <summary>
    /// Los números que ya tienen en la base esos trabajos de Control Print, en el historial o cobrados (para que el otro copie el
    /// mismo).
    /// </summary>
    internal static async Task<Dictionary<TrabajoDeControlPrint, int>> YaNumeradosAsync(PosDbContext db,
        IReadOnlyCollection<(Guid Sucursal, long Trabajo)> trabajos, CancellationToken ct)
    {
        var sucursales = trabajos.Select(t => t.Sucursal).Distinct().ToList();
        var numeros = trabajos.Select(t => t.Trabajo).Distinct().ToList();
        var historial = await db.Set<TrabajoHistorialControlPrint>().AsNoTracking()
            .Where(t => t.NumeroDelDia != null && sucursales.Contains(t.SucursalId) && numeros.Contains(t.TrabajoId))
            .Select(t => new { t.SucursalId, t.TrabajoId, t.DetectadoUtc, t.NumeroDelDia }).ToListAsync(ct);
        var cobrados = await db.Set<TrabajoControlPrintCobrado>().AsNoTracking()
            .Where(t => t.NumeroDelDia != null && sucursales.Contains(t.SucursalId) && numeros.Contains(t.TrabajoId))
            .Select(t => new { t.SucursalId, t.TrabajoId, t.DetectadoUtc, t.NumeroDelDia }).ToListAsync(ct);
        var conocidos = new Dictionary<TrabajoDeControlPrint, int>();
        foreach (var t in historial.Concat(cobrados))
            conocidos.TryAdd(new(Contador("controlprint", t.SucursalId, t.DetectadoUtc), t.TrabajoId), t.NumeroDelDia!.Value);
        return conocidos;
    }

    /// <summary>
    /// Si el guardado falla, la transacción regresa los contadores, así que las filas vuelven a quedar sin número: un reintento
    /// toma uno nuevo en vez de repetir el que se regresó.
    /// </summary>
    internal static void Deshacer(List<PorNumerar> filas)
    {
        foreach (var fila in filas)
        {
            fila.Entrada.Property(nameof(TrabajoImpresion.NumeroDelDia)).CurrentValue = null;
            fila.Entrada.Property(nameof(TrabajoImpresion.DiaDelNumero)).CurrentValue = null;
        }
    }

    /// <summary>Las filas nuevas sin número de este guardado (no lee la base).</summary>
    internal static List<PorNumerar> Buscar(ChangeTracker cambios)
    {
        var lista = new List<PorNumerar>();
        foreach (var e in cambios.Entries<TrabajoImpresion>().Where(e => e.State == EntityState.Added && e.Entity.NumeroDelDia is null))
            lista.Add(new(e, Contador("impresion", e.Entity.SucursalId, e.Entity.ImpresoUtc), Dia(e.Entity.ImpresoUtc), e.Entity.SucursalId, null));
        foreach (var e in cambios.Entries<TrabajoHistorialControlPrint>().Where(e => e.State == EntityState.Added && e.Entity.NumeroDelDia is null))
            lista.Add(new(e, Contador("controlprint", e.Entity.SucursalId, e.Entity.DetectadoUtc), Dia(e.Entity.DetectadoUtc), e.Entity.SucursalId, e.Entity.TrabajoId));
        foreach (var e in cambios.Entries<TrabajoControlPrintCobrado>().Where(e => e.State == EntityState.Added && e.Entity.NumeroDelDia is null))
            lista.Add(new(e, Contador("controlprint", e.Entity.SucursalId, e.Entity.DetectadoUtc), Dia(e.Entity.DetectadoUtc), e.Entity.SucursalId, e.Entity.TrabajoId));
        foreach (var e in cambios.Entries<CotizacionImpresion>().Where(e => e.State == EntityState.Added && e.Entity.NumeroDelDia is null))
            lista.Add(new(e, Contador("cotizacion", e.Entity.SucursalId, e.Entity.CreadaUtc), Dia(e.Entity.CreadaUtc), e.Entity.SucursalId, null));
        return lista;
    }

    /// <summary>
    /// Les pone su número, ya en la transacción del guardado (con el candado de escritura). <paramref name="yaNumerados"/> lee de
    /// la base el número de los trabajos de Control Print que ya tienen uno (en el historial o cobrados); <paramref name="subir"/>
    /// sube un contador y dice cuánto quedó (<see cref="Secuencia.Subir"/>).
    /// </summary>
    internal static async Task NumerarAsync(List<PorNumerar> filas,
        Func<IReadOnlyCollection<(Guid Sucursal, long Trabajo)>, Task<Dictionary<TrabajoDeControlPrint, int>>> yaNumerados, Func<string, Task<long>> subir)
    {
        var deControlPrint = filas.Where(f => f.TrabajoControlPrint is not null).Select(f => (f.SucursalId, f.TrabajoControlPrint!.Value)).Distinct().ToList();
        var conocidos = deControlPrint.Count > 0 ? await yaNumerados(deControlPrint) : [];
        foreach (var fila in filas)
        {
            int numero;
            if (fila.TrabajoControlPrint is { } trabajo && conocidos.TryGetValue(new(fila.Contador, trabajo), out var conocido))
                numero = conocido;
            else
            {
                numero = checked((int)await subir(fila.Contador));
                if (fila.TrabajoControlPrint is { } nuevo)
                    conocidos[new(fila.Contador, nuevo)] = numero;
            }
            fila.Entrada.Property(nameof(TrabajoImpresion.NumeroDelDia)).CurrentValue = numero;
            fila.Entrada.Property(nameof(TrabajoImpresion.DiaDelNumero)).CurrentValue = fila.Dia;
        }
    }
}
