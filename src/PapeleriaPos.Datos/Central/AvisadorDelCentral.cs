using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// Los avisos del central para el dueño (<see cref="AvisoDelCentral"/>): aquí vive la regla de «uno por sucursal y motivo mientras
/// dure». La usan quien recibe los lotes (<see cref="ReceptorDeLotes"/>) y quien cuadra (<see cref="CuadreDelCentral"/>), cada uno
/// con su registro. No guarda: quien llama hace <c>SaveChanges</c> con lo demás de su operación.
/// </summary>
public sealed class AvisadorDelCentral(TimeProvider reloj, ILogger registro)
{
    /// <summary>
    /// Un aviso para el dueño, en central.db y en el registro. Con <paramref name="motivo"/> (algo que dura), uno solo por sucursal y motivo
    /// mientras siga: si ya hay uno sin resolver, se le pone la fecha nueva y se le suma a su cuenta.
    /// </summary>
    public void Avisar(CentralDbContext central, Guid? sucursal, string? motivo, string texto)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var vigente = motivo is null ? null
            : central.Avisos.Local.FirstOrDefault(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null)
              ?? central.Avisos.FirstOrDefault(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null);
        if (vigente is not null)
        {
            vigente.Veces++;
            vigente.UltimaUtc = ahora;
            vigente.Texto = texto;
            return;
        }
        central.Avisos.Add(new AvisoDelCentral { SucursalId = sucursal, FechaUtc = ahora, UltimaUtc = ahora, Texto = texto, Motivo = motivo });
        registro.LogWarning("Aviso para el dueño: {Aviso}", texto);
    }

    /// <summary>Lo que avisaba ya no pasa: el aviso queda resuelto, y si vuelve a pasar es otro.</summary>
    public async Task ResolverAsync(CentralDbContext central, Guid? sucursal, string motivo, CancellationToken ct)
    {
        foreach (var aviso in await central.Avisos.Where(a => a.SucursalId == sucursal && a.Motivo == motivo && a.ResueltoUtc == null).ToListAsync(ct))
            aviso.ResueltoUtc = reloj.GetUtcNow().UtcDateTime;
    }
}
