namespace PapeleriaPos.Nucleo.Contratos;

// La transición a la red cifrada (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 6): lo que enseña Configuración › Cajas y
// el cierre del HTTP de la red. Aparte de Contratos.cs, que comparten muchos grupos.

/// <summary>En qué va la transición: «sin-empezar», «abierta» o «cerrada».</summary>
/// <param name="SeCierraUtc">Con la abierta: cuándo se cierra sola (7 días después de actualizar la caja principal).</param>
/// <param name="SinCifrar">Los equipos que todavía hablan sin cifrar (su llave es de la forma de antes).</param>
public sealed record TransicionDeLaRedDto(string Etapa, DateTime? InicioUtc, DateTime? SeCierraUtc, DateTime? CerradaUtc, IReadOnlyList<EquipoSinCifrarDto> SinCifrar);

/// <param name="EsPrincipal">La caja principal de esta instalación: al cerrar no se le quita el equipo; estrena su llave al abrir su ventana.</param>
public sealed record EquipoSinCifrarDto(Guid CajaId, string Caja, string? Equipo, bool EsPrincipal);

/// <summary>Cerrar el HTTP de la red antes del plazo: quien tiene «Dar de alta y quitar cajas», con su PIN otra vez.</summary>
public sealed record SolicitudCerrarLaRed(Guid UsuarioId, string? Pin = null);

/// <summary>Lo que pasó al cerrar: a cuántos equipos con la llave de antes se les quitó.</summary>
public sealed record LaRedCerradaDto(int EquiposQuitados);

/// <summary>Las rutas de la transición.</summary>
public static class RutasDeLaTransicion
{
    public const string Estado = "api/red-cifrada/transicion";

    public const string Cerrar = "api/red-cifrada/cerrar";
}
