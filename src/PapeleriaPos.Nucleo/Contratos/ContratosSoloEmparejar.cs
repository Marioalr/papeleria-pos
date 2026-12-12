using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Nucleo.Contratos;

/// <summary>Un archivo XML elegido en «Solo emparejar» (facturas viejas, sin recibirlas).</summary>
public sealed record ArchivoSoloEmparejar(string Nombre, string ContenidoBase64);

public sealed record SolicitudLeerSoloEmparejar(Guid UsuarioId, Guid SucursalId, IReadOnlyList<ArchivoSoloEmparejar> Archivos);

/// <summary>Una clave de proveedor que el POS todavía no reconoce en sus facturas.</summary>
public sealed record PendienteSoloEmparejarDto(
    string Clave, string? CodigoProveedor, string Descripcion, string? Unidad, int Facturas, long? CostoUnitarioCentavos,
    Guid? SugerenciaVarianteId, Guid? SugerenciaPresentacionId, string? Sugerencia);

/// <summary>Las claves por emparejar y ya emparejadas de un proveedor en los XML leídos.</summary>
public sealed record ProveedorSoloEmparejarDto(
    Guid? ProveedorId, string Rfc, string Nombre, bool EsNuevo, IReadOnlyList<string> ClavesYaEmparejadas,
    IReadOnlyList<PendienteSoloEmparejarDto> Pendientes);

public sealed record ErrorArchivoSoloEmparejarDto(string Archivo, string Motivo);

public sealed record LecturaSoloEmparejarDto(
    IReadOnlyList<ProveedorSoloEmparejarDto> Proveedores, IReadOnlyList<ErrorArchivoSoloEmparejarDto> Errores);

/// <summary>Un emparejamiento hecho en pantalla, para guardar solo la liga (y el código de barras si aplica).</summary>
public sealed record EmparejadoSoloEmparejar(
    string RfcProveedor, string? NombreProveedor, string? CodigoProveedor, string Descripcion, Guid VarianteId, Guid PresentacionId);

public sealed record SolicitudGuardarSoloEmparejar(
    Guid UsuarioId, Guid SucursalId, IReadOnlyList<EmparejadoSoloEmparejar> Emparejados, Guid? CajaId = null);

public sealed record ResultadoSoloEmparejarDto(int Guardados, int CodigosAgregados, int ProveedoresNuevos);
