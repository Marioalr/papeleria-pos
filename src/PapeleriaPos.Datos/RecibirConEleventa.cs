using System.Globalization;
using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Datos;

/// <summary>
/// Recibir mercancía en el POS con eleventa activo (docs/propuestas/recibir-mercancia-con-eleventa.md, R2): el «Interruptor con eleventa»
/// prendido (terminar el puente, sección 6; antes, «Recibir mercancía en el POS») abre aquí las tres formas de recibir (agregar inventario, a
/// ciegas y con factura), que con la lectura de eleventa prendida tienen el candado del inventario (<see cref="TrastiendaEnElPiloto"/>), y lo
/// recibido entra a la bandeja hacia eleventa (<see cref="TipoEnvioEleventa.Recepcion"/>) en la misma transacción. Si al guardar ya no está
/// prendido, no se guarda y la pantalla ofrece prenderlo otra vez (<see cref="InterruptorApagado"/>, M8). Los ajustes, las mermas y los
/// conteos siguen cerrados. Solo sirve para convivir con eleventa: se quita al dejarlo.
/// </summary>
public static class RecibirConEleventa
{
    /// <summary>Lo que dice el candado con el interruptor sin prender.</summary>
    public const string Cerrado = TrastiendaEnElPiloto.InventarioEnEleventa
        + " Para recibir aquí, prende el interruptor con eleventa arriba de la pantalla (Alt+E).";

    /// <summary>Si el «Interruptor con eleventa» de esta instalación está prendido.</summary>
    public static bool Prendido(PosDbContext db) => db.ElInterruptor == Nucleo.Contratos.EstadoDelInterruptor.Prendido;

    /// <summary>
    /// Si aquí se recibe: fuera del piloto, siempre (como siempre, sin preguntar nada a la base); con la lectura de eleventa prendida, solo con el
    /// puente escribiendo (<paramref name="escribe"/>, <c>Eleventa:Escribir</c>) y el interruptor prendido.
    /// </summary>
    public static Task<bool> SeRecibeAquiAsync(PosDbContext db, bool lecturaDeEleventa, bool escribe, CancellationToken ct = default) =>
        Task.FromResult(!lecturaDeEleventa || escribe && Prendido(db));

    /// <summary>
    /// Por qué aquí no se recibe, para la pantalla (sin tronar): vacío si se recibe. Sin la identidad de la instalación, su error. Si esta PC no
    /// puede prender el interruptor (no le escribe a eleventa lo del catálogo), que el inventario se lleva allá.
    /// </summary>
    public static async Task<string?> PorQueNoAsync(PosDbContext db, bool lecturaDeEleventa, bool escribe, CancellationToken ct = default)
    {
        if (!lecturaDeEleventa)
            return null;
        if (!escribe || db.Interruptor is not { DaDeAlta: true })
            return TrastiendaEnElPiloto.InventarioEnEleventa;
        if (await IdentidadDeLaInstalacion.SucursalAsync(db, ct) is null)
            return IdentidadDeLaInstalacion.SinSucursal;
        return Prendido(db) ? null : Cerrado;
    }

    /// <summary>
    /// El candado de recibir: va después de revisar el permiso, que manda primero. Con el interruptor sin prender, y esta PC pudiendo prenderlo,
    /// es que se apagó a media captura (<see cref="InterruptorApagado"/>). Si pasa, lo que se guarde a continuación lo pide prendido
    /// (<see cref="PosDbContext.ConElInterruptor"/>): si se apaga antes de guardar, no se guarda.
    /// </summary>
    public static async Task RevisarAsync(PosDbContext db, bool lecturaDeEleventa, bool escribe, CancellationToken ct = default)
    {
        if (await PorQueNoAsync(db, lecturaDeEleventa, escribe, ct) is { } porque)
            throw porque == Cerrado && db.Interruptor is { } interruptor ? new InterruptorApagado(interruptor.NoSeGuardo()) : new InvalidOperationException(porque);
        if (lecturaDeEleventa)
            db.ConElInterruptor = true;
    }

    /// <summary>Lo que llegó de una variante, como entró al kardex de aquí: en su unidad base, y lo que vale.</summary>
    /// <param name="CostoCapturado">Si el costo lo capturó alguien (la nota, o quien ve los costos); si no, a eleventa va sin costo.</param>
    public sealed record Recibido(Variante Variante, Cantidad Cantidad, long CostoCentavos, bool CostoCapturado = true);

    /// <summary>
    /// Pone una recepción en la bandeja hacia eleventa, sin guardar (lo guarda quien llama, con lo que recibió: se guardan los dos o
    /// ninguno). De cada variante, lo que llegó con su producto de eleventa y la marca de la recepción. Lo que eleventa no tiene se queda solo
    /// aquí (su existencia ya vive solo aquí), salvo que su alta vaya en camino en la bandeja, o que se esté creando en este mismo guardado
    /// («¿Cuántas hay?»; su alta entra en cualquier estado del interruptor): entonces la recepción espera a su alta. Lo que ya existía solo aquí no se da de alta por recibirlo
    /// (terminar el puente, PR 2; su alta, con su existencia inicial, llega con el PR 5), así que ninguna recepción queda por revisar por
    /// falta de alta. Lo que no lleva inventario no va. Si no queda nada, no entra nada a la bandeja. Regresa el envío, si entró.
    /// </summary>
    /// <param name="compraId">La compra cerrada o la factura recibida; o, con <paramref name="entradaId"/>, la entrada de «Agregar inventario».</param>
    public static async Task<EnvioAEleventa?> EncolarAsync(PosDbContext db, Guid? compraId, Guid? entradaId, IReadOnlyList<Recibido> recibido,
        DateTime ahoraUtc, CancellationToken ct = default)
    {
        if ((compraId is null) == (entradaId is null))
            throw new ArgumentException("Una recepción es de una compra o de una entrada de «Agregar inventario».");
        var deEleventa = await ProductosDeEleventaAsync(db, recibido.Select(r => r.Variante.Id), ct);
        var sinEleventa = recibido.Select(r => r.Variante.Id).Where(v => !deEleventa.ContainsKey(v)).ToList();
        var altaEnCamino = sinEleventa.Count == 0 ? [] : await BandejaDelCatalogo.AltasEnCaminoAsync(db, sinEleventa, conPorRevisar: false, ct);
        // La que se crea en este guardado (su alta entra al guardar, en cualquier estado del interruptor, antes que esta recepción en la vuelta).
        if (db.Interruptor is { DaDeAlta: true })
            altaEnCamino.UnionWith(recibido.Where(r => db.Entry(r.Variante).State == EntityState.Added).Select(r => r.Variante.Id));
        var productoIds = recibido.Select(r => r.Variante.ProductoId).Distinct().ToList();
        var productos = await db.Productos.AsNoTracking().Where(p => productoIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.LlevaInventario, ct);
        // Lo de una misma variante (dos presentaciones, dos renglones) va junto; el puente junta además lo del mismo producto de eleventa.
        var renglones = recibido.Where(r => r.Cantidad.EsPositiva && productos.GetValueOrDefault(r.Variante.ProductoId)
                && (deEleventa.ContainsKey(r.Variante.Id) || altaEnCamino.Contains(r.Variante.Id)))
            .GroupBy(r => r.Variante.Id)
            .Select(g => new
            {
                Variante = g.Key, Cantidad = g.Aggregate(Cantidad.Cero, (s, r) => s + r.Cantidad), Costo = g.Sum(r => r.CostoCentavos),
                Capturado = g.All(r => r.CostoCapturado),
            })
            .ToList();
        if (renglones.Count == 0)
            return null;

        var envio = new EnvioAEleventa { Tipo = TipoEnvioEleventa.Recepcion, CompraId = compraId, EntradaInventarioId = entradaId, CreadoUtc = ahoraUtc };
        db.EnviosAEleventa.Add(envio);
        var marca = await MarcaAsync(db, ahoraUtc, renglones.Select(r => r.Variante).ToList(),
            renglones.Where(r => deEleventa.ContainsKey(r.Variante)).Select(r => deEleventa[r.Variante]).ToList(), ct);
        foreach (var r in renglones)
            db.RecepcionesEnEleventa.Add(new RecepcionEleventaRenglon
            {
                EnvioId = envio.Id, VarianteId = r.Variante, ProductoEleventa = deEleventa.TryGetValue(r.Variante, out var id) ? id : null,
                Cantidad = r.Cantidad, CostoCentavos = r.Costo, CostoCapturado = r.Capturado, MarcaUtc = marca,
            });
        return envio;
    }

    /// <summary>
    /// La marca de una recepción nueva: la hora al segundo, fijada una sola vez. Eleventa reconoce una recepción por su marca, su producto y su
    /// cantidad: dos recepciones del POS con un mismo producto (o una misma variante) nunca llevan la misma marca. Si ese segundo ya lo usa otra
    /// con alguno de estos productos, va al siguiente segundo libre. Solo choca con las de ese momento: si la hora de la PC estuvo adelantada un
    /// día, lo de después no se queda con fecha del futuro (revisión de #305).
    /// </summary>
    private static async Task<DateTime> MarcaAsync(PosDbContext db, DateTime ahoraUtc, IReadOnlyList<Guid> variantes, IReadOnlyList<int> productos,
        CancellationToken ct)
    {
        var marca = AlSegundo(ahoraUtc);
        var hasta = marca.AddMinutes(10);
        var ocupadas = (await db.RecepcionesEnEleventa.AsNoTracking()
                .Where(r => r.MarcaUtc >= marca && r.MarcaUtc <= hasta
                    && (variantes.Contains(r.VarianteId) || r.ProductoEleventa != null && productos.Contains(r.ProductoEleventa.Value)))
                .Select(r => r.MarcaUtc).ToListAsync(ct))
            .Concat(db.ChangeTracker.Entries<RecepcionEleventaRenglon>().Select(e => e.Entity)
                .Where(r => variantes.Contains(r.VarianteId) || r.ProductoEleventa is { } p && productos.Contains(p)).Select(r => r.MarcaUtc))
            .ToHashSet();
        while (ocupadas.Contains(marca))
            marca = marca.AddSeconds(1);
        return marca;
    }

    private static DateTime AlSegundo(DateTime hora) => new(hora.Ticks - hora.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

    /// <summary>De estas variantes, su <c>PRODUCTOS.ID</c> de eleventa (el de la importación o la lectura); las dadas de alta aquí no están.</summary>
    public static async Task<Dictionary<Guid, int>> ProductosDeEleventaAsync(PosDbContext db, IEnumerable<Guid> variantes, CancellationToken ct = default)
    {
        var ids = variantes.Distinct().ToList();
        if (ids.Count == 0)
            return [];
        var mapeos = await db.MapeosImportacion.AsNoTracking()
            .Where(m => m.Origen == TrastiendaEnElPiloto.Eleventa && m.Entidad == nameof(Variante) && ids.Contains(m.IdNuevo))
            .Select(m => new { m.IdNuevo, m.IdOrigen }).ToListAsync(ct);
        // Si una variante tuviera dos, el menor, como las ventas: siempre el mismo.
        var resultado = new Dictionary<Guid, int>();
        foreach (var m in mapeos)
            if (int.TryParse(m.IdOrigen, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                resultado[m.IdNuevo] = resultado.TryGetValue(m.IdNuevo, out var ya) ? Math.Min(ya, id) : id;
        return resultado;
    }
}
