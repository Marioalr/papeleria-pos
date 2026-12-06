using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Nucleo.Contratos;

// ── Usuarios y permisos (entrega 1) ──────────────────────────────────────────
// Todo lo hace quien entró a la caja (UsuarioId: el de la sesión) con «Usuarios y permisos» en «Puede». Cada cambio se guarda al
// momento y queda en la bitácora. Desde la auditoría 2 (A6-10, lo mínimo), cada cambio lleva otra vez el PIN de quien entró
// (PinDeQuienEntro): la pantalla lo pide una vez y lo manda con cada cambio mientras esté abierta. Ver la lista no lo pide.

/// <summary>Los códigos de lo que no deja cambiar usuarios y permisos: la pantalla vuelve a pedir el PIN.</summary>
public static class RechazosDeUsuarios
{
    /// <summary>Faltó el PIN de quien entró, no es el suyo o ya fueron demasiados intentos.</summary>
    public const string Pin = "pin-de-quien-entro";

    /// <summary>Un cambio sin el PIN (una caja de antes, que no lo pide): no cuenta como intento.</summary>
    public const string EscribeTuPin = "Escribe tu PIN para cambiar usuarios y permisos. Si esta caja no te lo pide, actualízala.";
}

/// <summary>
/// La pantalla «Usuarios y permisos»: los usuarios de la tienda (los activos por nombre y al final los dados de baja), cada
/// uno con sus permisos, y los de defecto.
/// </summary>
/// <param name="Elegido">El que se acaba de dar de alta, para enseñarlo.</param>
public sealed record UsuariosYPermisosDto(IReadOnlyList<UsuarioYPermisosDto> Usuarios, IReadOnlyList<Permiso> Defecto, Guid? Elegido = null);

/// <param name="Usuario">Con el que se entra donde todavía se escribe (el celular, dar de alta una caja, autorizar sin las fichas).</param>
/// <param name="Resumen">«Todos los permisos», «Permisos por defecto» o lo que tiene de más.</param>
/// <param name="PrimeraCuenta">La que se creó al instalar con todos los permisos (al migrar, el dueño).</param>
/// <param name="Permisos">Uno por acción, en su orden (fuera de «Puede», con el límite que tenía, que no cuenta).</param>
/// <param name="SinPin">Todavía no tiene PIN (vino de eleventa): no entra hasta que se le ponga aquí.</param>
/// <param name="EleventaId">
/// Su <c>USUARIOS.ID</c> de eleventa, si vino de allá: a su nombre se anota en eleventa lo que hace en la caja 2. Su nombre y
/// si está dado de baja los pone la lectura de eleventa.
/// </param>
public sealed record UsuarioYPermisosDto(
    Guid Id, string Nombre, string Usuario, bool Activo, string Resumen, bool PrimeraCuenta, IReadOnlyList<Permiso> Permisos, bool SinPin = false,
    int? EleventaId = null);

/// <summary>Un permiso de un usuario o de los de defecto, como quedó: «Puede» (con su límite o sin él), «Con autorización» o «No».</summary>
/// <param name="UmbralCentavos">
/// En «Puede»: hasta dónde (en el descuento, centésimas de porcentaje: 1000 = 10 %); vacío, sin límite. En «Con
/// autorización» y en «No» no se toma: se queda el que tenía, sin contar, para cuando vuelva a «Puede».
/// </param>
/// <param name="PideMotivo">Vacío: el que ya tenía.</param>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudPermisoUsuario(Guid UsuarioId, AccionControlada Accion, NivelPermiso Nivel, long? UmbralCentavos = null, bool? PideMotivo = null,
    string? PinDeQuienEntro = null);

/// <summary>«Copiar los permisos de…»: todos los de <paramref name="DeUsuarioId"/>.</summary>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudCopiarPermisos(Guid UsuarioId, Guid DeUsuarioId, string? PinDeQuienEntro = null);

/// <summary>«Todos» y «Los de defecto»: quién lo hace.</summary>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudUsuarios(Guid UsuarioId, string? PinDeQuienEntro = null);

/// <summary>Un usuario nuevo: su nombre y su PIN de 4 cifras. Empieza con los permisos por defecto.</summary>
/// <param name="Pin">El del usuario nuevo.</param>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudNuevoUsuario(Guid UsuarioId, string Nombre, string Pin, string? PinDeQuienEntro = null);

/// <summary>El PIN nuevo de un usuario (la pantalla lo pide dos veces).</summary>
/// <param name="Pin">El nuevo, del usuario de la ruta.</param>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudPinUsuario(Guid UsuarioId, string Pin, string? PinDeQuienEntro = null);

/// <summary>Dar de baja a un usuario (ya no entra ni autoriza) o volverlo a dar de alta.</summary>
/// <param name="PinDeQuienEntro">El PIN de quien entró (<see cref="UsuarioId"/>), otra vez.</param>
public sealed record SolicitudActivarUsuario(Guid UsuarioId, bool Activo, string? PinDeQuienEntro = null);
