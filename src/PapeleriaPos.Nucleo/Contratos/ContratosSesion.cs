namespace PapeleriaPos.Nucleo.Contratos;

// Lo nuevo de la sesión y TLS (auditoría 2, grupo 2G; docs/propuestas/sesion-y-tls.md). Va aparte de Contratos.cs, que comparten muchos
// grupos: ninguno de los de antes cambia.

/// <summary>
/// La prueba de identidad versión 2 (<c>api/identidad/2</c>, solo por TLS): la prueba (HMAC, <c>Descubrimiento.PruebaDos</c>), la llave
/// pública del servicio, el puerto TLS en que contestó y la firma de todo eso con la llave del servicio.
/// </summary>
public sealed record IdentidadServicioDosDto(string Prueba, string LlaveDelServicio, int PuertoCifrado, string Firma);
