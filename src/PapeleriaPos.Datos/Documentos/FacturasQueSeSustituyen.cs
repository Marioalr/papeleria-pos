using Microsoft.EntityFrameworkCore;
using PapeleriaPos.Nucleo.Inventario;

namespace PapeleriaPos.Datos.Documentos;

/// <summary>
/// Revisa si una factura sustituye a otra ya cargada o recibida (<c>CfdiRelacionados</c> con <c>TipoRelacion="04"</c>), o si otra que
/// ya se cargó o recibió la sustituyó a ella (auditoría 2, A13-51). Sirve también para las facturas guardadas antes de este cambio:
/// busca el folio fiscal en los XML de ese proveedor y solo lee los que lo traen para confirmar.
/// </summary>
internal static class FacturasQueSeSustituyen
{
    public static async Task<IReadOnlyList<string>> RevisarAlCargarAsync(
        PosDbContext db, Guid sucursalId, string? uuid, string? rfcEmisor, IReadOnlyList<string>? sustituyeA, CancellationToken ct)
    {
        var avisos = new List<string>();
        var abiertasDirectas = new HashSet<Guid>();
        if (sustituyeA is { Count: > 0 })
        {
            var buscados = sustituyeA.Select(u => u.Trim().ToUpperInvariant()).Where(u => u.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (buscados.Count > 0)
            {
                var relacionadas = await db.ComprasDocumentos.AsNoTracking()
                    .Where(d => d.Uuid != null && buscados.Contains(d.Uuid))
                    .Join(db.Compras, d => d.CompraId, c => c.Id, (d, c) => new { DocFolio = d.Folio, d.Uuid, CompraId = c.Id, c.SucursalId, CompraFolio = c.Folio, c.Estado })
                    .Where(x => x.Estado != EstadoCompra.Cancelada)
                    .ToListAsync(ct);

                if (relacionadas.FirstOrDefault(x => x.Estado == EstadoCompra.Cerrada) is { } cerrada)
                    throw new InvalidOperationException(
                        $"Esta factura sustituye a {NombreFactura(cerrada.DocFolio, cerrada.Uuid)}, que ya entró en la compra C-{cerrada.CompraFolio}{OtraSucursal(cerrada.SucursalId, sucursalId)}: "
                        + "no se carga ni se guarda el XML (consérvalo para tu contador). Si cambió algo de lo que llegó, corrígelo con un ajuste.");

                foreach (var r in relacionadas)
                {
                    if (!abiertasDirectas.Add(r.CompraId))
                        continue;
                    avisos.Add(
                        $"Sustituye a {NombreFactura(r.DocFolio, r.Uuid)} (compra C-{r.CompraFolio}{OtraSucursal(r.SucursalId, sucursalId)}, sin recibir): recibe solo una de las dos y descarta la otra.");
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(uuid) && !string.IsNullOrWhiteSpace(rfcEmisor))
        {
            var uuidBuscado = uuid.Trim().ToUpperInvariant();
            var rfc = rfcEmisor.Trim().ToUpperInvariant();
            var candidatas = db.ComprasDocumentos.AsNoTracking()
                .Where(d => d.Tipo == TipoDocumentoProveedor.Xml && d.RfcEmisor == rfc)
                .Join(db.Compras, d => d.CompraId, c => c.Id, (d, c) => new { DocFolio = d.Folio, d.Uuid, d.Contenido, CompraId = c.Id, c.SucursalId, CompraFolio = c.Folio, c.Estado })
                .Where(x => x.Estado != EstadoCompra.Cancelada)
                .AsAsyncEnumerable();

            var abiertasInversas = new HashSet<Guid>();
            await foreach (var x in candidatas.WithCancellation(ct))
            {
                if (string.Equals(x.Uuid, uuidBuscado, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!EsSustitutaDe(x.Contenido, uuidBuscado))
                    continue;
                if (x.Estado == EstadoCompra.Cerrada)
                    throw new InvalidOperationException(
                        $"A esta factura la sustituyó {NombreFactura(x.DocFolio, x.Uuid)}, que ya entró en la compra C-{x.CompraFolio}{OtraSucursal(x.SucursalId, sucursalId)}: "
                        + "no se carga ni se guarda el XML (consérvalo para tu contador). Si cambió algo de lo que llegó, corrígelo con un ajuste.");
                if (abiertasInversas.Add(x.CompraId))
                    avisos.Add(
                        $"La sustituyó {NombreFactura(x.DocFolio, x.Uuid)} (compra C-{x.CompraFolio}{OtraSucursal(x.SucursalId, sucursalId)}, sin recibir): recibe solo una de las dos y descarta la otra.");
            }
        }

        return avisos;
    }

    public static async Task RevisarAlRecibirAsync(PosDbContext db, Compra compra, CancellationToken ct)
    {
        var propios = await db.ComprasDocumentos.AsNoTracking()
            .Where(d => d.CompraId == compra.Id && d.Tipo == TipoDocumentoProveedor.Xml)
            .Select(d => new { d.Uuid, d.RfcEmisor, d.Contenido })
            .ToListAsync(ct);
        if (propios.Count == 0)
            return;

        var sustituyeA = propios.SelectMany(p => LectorCfdi.Sustituidos(p.Contenido)).Distinct(StringComparer.Ordinal).ToList();
        if (sustituyeA.Count > 0)
        {
            var cerrada = await db.ComprasDocumentos.AsNoTracking()
                .Where(d => d.CompraId != compra.Id && d.Uuid != null && sustituyeA.Contains(d.Uuid))
                .Join(db.Compras, d => d.CompraId, c => c.Id, (d, c) => new { DocFolio = d.Folio, d.Uuid, c.SucursalId, CompraFolio = c.Folio, c.Estado })
                .FirstOrDefaultAsync(x => x.Estado == EstadoCompra.Cerrada, ct);
            if (cerrada is not null)
                throw new InvalidOperationException(
                    $"Esta factura sustituye a {NombreFactura(cerrada.DocFolio, cerrada.Uuid)}, que ya entró en la compra C-{cerrada.CompraFolio}{OtraSucursal(cerrada.SucursalId, compra.SucursalId)}: "
                    + "no se recibe otra vez. Descártala (si cambió algo de lo que llegó, corrígelo con un ajuste).");
        }

        foreach (var propio in propios)
        {
            if (string.IsNullOrWhiteSpace(propio.Uuid) || string.IsNullOrWhiteSpace(propio.RfcEmisor))
                continue;
            var uuidBuscado = propio.Uuid.Trim().ToUpperInvariant();
            var rfc = propio.RfcEmisor.Trim().ToUpperInvariant();
            var candidatas = db.ComprasDocumentos.AsNoTracking()
                .Where(d => d.CompraId != compra.Id && d.Tipo == TipoDocumentoProveedor.Xml && d.RfcEmisor == rfc)
                .Join(db.Compras, d => d.CompraId, c => c.Id, (d, c) => new { DocFolio = d.Folio, d.Uuid, d.Contenido, c.SucursalId, CompraFolio = c.Folio, c.Estado })
                .Where(x => x.Estado == EstadoCompra.Cerrada)
                .AsAsyncEnumerable();

            await foreach (var x in candidatas.WithCancellation(ct))
            {
                if (string.Equals(x.Uuid, uuidBuscado, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!EsSustitutaDe(x.Contenido, uuidBuscado))
                    continue;
                throw new InvalidOperationException(
                    $"A esta factura la sustituyó {NombreFactura(x.DocFolio, x.Uuid)}, que ya entró en la compra C-{x.CompraFolio}{OtraSucursal(x.SucursalId, compra.SucursalId)}: "
                    + "no se recibe otra vez. Descártala (si cambió algo de lo que llegó, corrígelo con un ajuste).");
            }
        }
    }

    private static bool EsSustitutaDe(byte[] contenido, string uuidBuscado) =>
        (ContieneUuid(contenido, uuidBuscado) || EsUtf16(contenido))
        && LectorCfdi.Sustituidos(contenido).Contains(uuidBuscado, StringComparer.Ordinal);

    private static bool EsUtf16(ReadOnlySpan<byte> contenido) =>
        contenido.Length >= 2 && (contenido[0] == 0xFF && contenido[1] == 0xFE || contenido[0] == 0xFE && contenido[1] == 0xFF);

    internal static bool ContieneUuid(ReadOnlySpan<byte> xml, string uuid)
    {
        if (string.IsNullOrEmpty(uuid) || xml.Length < uuid.Length)
            return false;
        Span<byte> buscado = uuid.Length <= 64 ? stackalloc byte[uuid.Length] : new byte[uuid.Length];
        for (var i = 0; i < uuid.Length; i++)
        {
            var c = uuid[i];
            if (c > 0x7F)
                return false;
            buscado[i] = (byte)char.ToUpperInvariant(c);
        }
        var primeroMayus = buscado[0];
        var primeroMinus = (byte)char.ToLowerInvariant((char)primeroMayus);
        var indice = 0;
        while (indice <= xml.Length - buscado.Length)
        {
            var pos = primeroMayus == primeroMinus
                ? xml[indice..].IndexOf(primeroMayus)
                : xml[indice..].IndexOfAny(primeroMayus, primeroMinus);
            if (pos < 0)
                return false;
            indice += pos;
            if (indice > xml.Length - buscado.Length)
                return false;
            var coincide = true;
            for (var j = 1; j < buscado.Length; j++)
            {
                var b = xml[indice + j];
                if (b is >= (byte)'a' and <= (byte)'z')
                    b = (byte)(b - 32);
                if (b != buscado[j])
                {
                    coincide = false;
                    break;
                }
            }
            if (coincide)
                return true;
            indice++;
        }
        return false;
    }

    private static string NombreFactura(string? folio, string? uuid) =>
        !string.IsNullOrWhiteSpace(folio) ? $"la {folio}" : uuid is not null ? $"la factura {uuid}" : "otra factura";

    private static string OtraSucursal(Guid deLaOtra, Guid actual) => deLaOtra == actual ? "" : " de otra sucursal";
}
