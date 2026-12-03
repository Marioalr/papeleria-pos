using PapeleriaPos.Datos;

namespace PapeleriaPos.Impresiones.Servicio;

/// <summary>
/// Lo que el POS dice del producto de un servicio registrado (2026-12-02; docs/propuestas/servicios-en-las-impresiones.md): si está para cobrar
/// el servicio con él (activo, con precio y, en el piloto, ligado a eleventa). El catálogo es del POS: el módulo solo pregunta, para que F2 diga
/// en la tarjeta que un servicio marcado se cobrará en «Impresiones» porque su producto ya no está. Sin él (un servicio sin el POS), no se dice.
/// </summary>
public interface IProductosDeLosServicios
{
    Task<bool> EstaAsync(PosDbContext db, Guid sucursalId, string codigo, CancellationToken ct = default);
}
