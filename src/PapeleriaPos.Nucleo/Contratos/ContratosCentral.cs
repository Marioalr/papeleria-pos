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
/// <param name="SeEnlazaAqui">
/// Si desde donde se preguntó se puede enlazar: la ventana de la caja principal, en la PC del servicio. Desde otra caja, el celular o la
/// página del servicio en el navegador, no (la tarjeta dice dónde se hace). Un servicio de antes no lo dice.
/// </param>
/// <param name="CuadreComo">
/// Cómo va el cuadre diario con el central (<c>ComoVaElCuadre</c>): <c>TodaviaNo</c>, <c>Coincide</c>, <c>Corrigiendo</c>,
/// <c>Diferencia</c>, <c>VersionesDistintas</c> o <c>CentralViejo</c>. Nulo desde un servicio de antes.
/// </param>
/// <param name="UltimoCuadreUtc">Cuándo fue el último cuadre, con el reloj de esta PC; nulo si todavía no hay ninguno.</param>
/// <param name="CuadreTablas">Las tablas que se están corrigiendo o las que quedaron en diferencia (nunca importes ni filas).</param>
public sealed record EstadoDelCentralDto(
    bool Enlazada, string? Direccion, string Como, string? Motivo, DateTime DesdeUtc, DateTime? UltimaSubidaUtc, int Pendientes, bool BandejaEncendida,
    bool SeEnlazaAqui = false, string? CuadreComo = null, DateTime? UltimoCuadreUtc = null, IReadOnlyList<string>? CuadreTablas = null);

/// <summary>Enlazar la tienda con el central: su dirección, el código de un solo uso que dio <c>central-codigo</c> y el PIN de quien enlaza.</summary>
/// <param name="UsuarioId">Quien entró a la caja: con «Configuración de la tienda».</param>
/// <param name="Pin">El PIN de quien entró, otra vez, como al restaurar un respaldo. Sin él no se enlaza.</param>
public sealed record SolicitudEnlaceDelCentral(Guid UsuarioId, string Direccion, string Codigo, string Pin = "");

/// <summary>Los códigos de lo que no deja enlazar: la tarjeta lleva el foco a lo que hay que corregir.</summary>
public static class RechazosDelEnlace
{
    /// <summary>No es la ventana de la caja principal en la PC del servicio (otra caja, el celular, el navegador u otra PC).</summary>
    public const string SoloLaPrincipal = "solo-la-principal";

    /// <summary>El PIN no es el de quien enlaza (o ya fueron demasiados intentos).</summary>
    public const string Pin = "pin-del-enlace";

    /// <summary>La dirección no es la IP de NetBird del central.</summary>
    public const string Direccion = "direccion-del-central";
}

/// <summary>
/// Desenlazar o reintentar, con «Configuración de la tienda» y solo desde la ventana de la caja principal, como enlazar (auditoría 2,
/// la llave del celular sin administración).
/// </summary>
/// <param name="Pin">Para desenlazar, el PIN de quien entró, otra vez, como al enlazar. Reintentar no lo pide.</param>
public sealed record SolicitudDelCentral(Guid UsuarioId, string Pin = "");
