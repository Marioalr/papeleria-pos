using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Datos;
using PapeleriaPos.Nucleo;
using PapeleriaPos.Nucleo.Avisos;
using PapeleriaPos.Nucleo.Catalogo;
using PapeleriaPos.Nucleo.Ventas;

namespace PapeleriaPos.Eleventa;

/// <summary>Lo que se le manda a eleventa de una apertura de paquete, o por qué no va ahora.</summary>
public sealed record AperturaArmada(AperturaParaEleventa? Apertura, string? Espera = null, bool Descartada = false, string? PorRevisar = null);

/// <summary>
/// La apertura de un paquete en el POS hacia eleventa (terminar el puente, docs/propuestas/puente-terminacion.md, sección 4; PR 4):
/// la bandeja la lleva como un envío más (<see cref="TipoEnvioEleventa.AperturaDePaquete"/>) y el puente la escribe como dos ajustes
/// en una sola transacción (<see cref="EnvioEleventa.AbrirPaqueteAsync(FirebirdSql.Data.FirebirdClient.FbConnection, CajaEnEleventa, AperturaParaEleventa, CancellationToken)"/>).
/// Mientras está pendiente o por revisar, la lectura la cuenta en las dos variantes (M3).
/// </summary>
public static class AperturasParaEleventa
{
    public const string SePerdio = "Eleventa ya no tiene los ajustes de esta apertura: se perdió al restaurar un respaldo. "
        + "Reintenta para escribirla otra vez, o captúrala a mano en eleventa y márcala «Ya la capturé en eleventa».";

    public const string EsperaElAlta = "Espera a que eleventa tenga ";

    public const string ClaveDelAviso = "apertura-eleventa:";

    public static async Task<AperturaArmada> ArmarAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var a = await db.AperturasEnEleventa.SingleOrDefaultAsync(x => x.EnvioId == envio.Id, ct);
        if (a is null)
            return new(null, Descartada: true);

        if (a.ProductoOrigenEleventa is null || a.ProductoDestinoEleventa is null)
        {
            var ya = await RecibirConEleventa.ProductosDeEleventaAsync(db, [a.OrigenId, a.DestinoId], ct);
            if (a.ProductoOrigenEleventa is null && ya.TryGetValue(a.OrigenId, out var pO))
                a.ProductoOrigenEleventa = pO;
            if (a.ProductoDestinoEleventa is null && ya.TryGetValue(a.DestinoId, out var pD))
                a.ProductoDestinoEleventa = pD;

            var faltan = new List<Guid>();
            if (a.ProductoOrigenEleventa is null)
                faltan.Add(a.OrigenId);
            if (a.ProductoDestinoEleventa is null)
                faltan.Add(a.DestinoId);
            if (faltan.Count > 0)
            {
                var nombres = await NombresAsync(db, faltan, ct);
                var enLaBandeja = await db.EnviosAEleventa.AsNoTracking()
                    .Where(e => e.Tipo == TipoEnvioEleventa.Producto && e.Estado == EstadoEnvioEleventa.Pendiente && e.VarianteId != null && faltan.Contains(e.VarianteId.Value))
                    .Select(e => e.VarianteId!.Value).Distinct().CountAsync(ct);
                var lista = string.Join(" y ", nombres.Select(n => $"«{n}»"));
                return enLaBandeja == faltan.Count
                    ? new(null, Espera: $"{EsperaElAlta}{lista}: su alta va en la bandeja y la apertura va detrás.")
                    : new(null, PorRevisar: $"Eleventa no tiene {lista} y su alta ya no está en la bandeja (quedó por revisar o se descartó): arréglala y reintenta.");
            }
        }

        return new(new AperturaParaEleventa(
            a.ProductoOrigenEleventa!.Value, a.CantidadOrigen.EnUnidades,
            a.ProductoDestinoEleventa!.Value, a.CantidadDestino.EnUnidades,
            HoraMexico.ALocal(a.MarcaUtc)));
    }

    public static async Task AlQuedarAsync(PosDbContext db, EnvioAEleventa envio, AperturaEnEleventa? resultado, CancellationToken ct = default)
    {
        if (envio.Tipo != TipoEnvioEleventa.AperturaDePaquete || await SucursalAsync(db, envio, ct) is not { } sucursal)
            return;
        var avisos = new RegistroAvisos(db);
        switch (envio.Estado)
        {
            case EstadoEnvioEleventa.Enviada:
                if (resultado is not null && await db.AperturasEnEleventa.SingleOrDefaultAsync(x => x.EnvioId == envio.Id, ct) is { } a)
                {
                    a.AjusteOrigenEleventa = resultado.AjusteOrigenId;
                    a.AjusteDestinoEleventa = resultado.AjusteDestinoId;
                }
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, ct: ct);
                break;
            case EstadoEnvioEleventa.PorRevisar:
                await avisos.PonerAsync(new AvisoNuevo(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, NivelAviso.Atencion,
                    $"{await QueEsAsync(db, envio, ct)} no entró a eleventa",
                    $"{envio.Error ?? "Eleventa no la tomó."} La existencia de aquí se queda con la apertura. "
                    + "En el puente con eleventa: reintentar o marcarla «Ya la capturé en eleventa»."), ct);
                break;
            default:
                await avisos.QuitarAsync(sucursal, ModulosDeAvisos.Inventario.Clave, ClaveDelAviso + envio.Id, ct: ct);
                break;
        }
    }

    public static async Task<Guid?> SucursalAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default) =>
        envio.AperturaPaqueteId is { } id
            ? await db.AperturasPaquete.AsNoTracking().Where(a => a.Id == id).Select(a => (Guid?)a.SucursalId).FirstOrDefaultAsync(ct)
            : null;

    public static async Task<string> QueEsAsync(PosDbContext db, EnvioAEleventa envio, CancellationToken ct = default)
    {
        var a = await db.AperturasEnEleventa.AsNoTracking().FirstOrDefaultAsync(x => x.EnvioId == envio.Id, ct);
        if (a is null)
            return "Apertura de paquete";
        var nombres = await NombresAsync(db, [a.OrigenId, a.DestinoId], ct);
        return $"Abrir paquete: {a.CantidadOrigen} «{nombres[0]}» → {a.CantidadDestino} «{nombres[1]}»";
    }

    private static async Task<List<string>> NombresAsync(PosDbContext db, IEnumerable<Guid> variantes, CancellationToken ct)
    {
        var ids = variantes.ToList();
        var nombres = await db.Variantes.AsNoTracking().Where(v => ids.Contains(v.Id))
            .Select(v => new { v.Id, v.Descripcion, v.Producto!.Nombre, v.NombreEnEleventa }).ToDictionaryAsync(v => v.Id, ct);
        return ids.Select(id => nombres.TryGetValue(id, out var v)
            ? NombresConEleventa.ConElDeEleventa(NombresConEleventa.DeAqui(v.Nombre, v.Descripcion), v.NombreEnEleventa)
            : "?").ToList();
    }
}
