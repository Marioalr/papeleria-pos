namespace PapeleriaPos.Nucleo.Contratos;

/// <summary>
/// La tarjeta «Central» de Configuración (docs/propuestas/central-subida-y-cuadre.md, «La tarjeta «Central»»): si la tienda está enlazada y
/// cómo va la subida. Nunca la llave.
/// </summary>
/// <param name="Direccion">El central, si está enlazada.</param>
/// <param name="Como">
/// Cómo va: «SinEnlace», «EnPausa», «AlDia», «Subiendo», «SinConexion», «Esperando» o «Detenida» (<c>ComoVaLaSubida</c> del servicio).
/// </param>
/// <param name="Motivo">Por qué está en pausa, esperando o detenida, en palabras.</param>
/// <param name="DesdeUtc">Desde cuándo va así.</param>
/// <param name="UltimaSubidaUtc">La última vez que el central aceptó un lote de esta base (se guarda en la base: sobrevive a un reinicio).</param>
/// <param name="Pendientes">Cuántas filas faltan por subir (las marcas de la bandeja).</param>
/// <param name="BandejaEncendida">Si los disparadores de la bandeja están puestos (lo que se escribe se marca).</param>
public sealed record EstadoDelCentralDto(
    bool Enlazada, string? Direccion, string Como, string? Motivo, DateTime DesdeUtc, DateTime? UltimaSubidaUtc, int Pendientes, bool BandejaEncendida);

/// <summary>Enlazar la tienda con el central: su dirección y el código de un solo uso que dio <c>central-codigo</c>.</summary>
/// <param name="UsuarioId">Quien entró a la caja: con «Configuración de la tienda».</param>
public sealed record SolicitudEnlaceDelCentral(Guid UsuarioId, string Direccion, string Codigo);

/// <summary>Desenlazar o reintentar, con «Configuración de la tienda».</summary>
public sealed record SolicitudDelCentral(Guid UsuarioId);
