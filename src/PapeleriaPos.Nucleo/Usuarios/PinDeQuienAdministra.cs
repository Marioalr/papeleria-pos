using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Nucleo.Usuarios;

/// <summary>
/// El PIN de quien administra (auditoría 2, A6-18 y 2G; docs/propuestas/sesion-y-tls.md, decisión 2, b): quien tiene «Usuarios y permisos»,
/// «Dar de alta y quitar cajas» o «Configuración de la tienda» usa un PIN de <see cref="Cifras"/> cifras, y uno puesto antes de la red
/// cifrada (pudo verse en la red) lo cambia antes de cualquier otra cosa, por uno distinto. Los cajeros siguen con
/// <see cref="FichasEntrada.CifrasPin"/>.
/// <para>
/// El hash no dice cuántas cifras tiene el PIN: el largo se revisa al ponerlo y al entrar, con el que se teclea. Así, a quien le dan
/// esos permisos con un PIN de cajero, la próxima vez que entra se le pide el largo.
/// </para>
/// </summary>
public static class PinDeQuienAdministra
{
    /// <summary>Las cifras del PIN de quien administra.</summary>
    public const int Cifras = 6;

    /// <summary>Los permisos que hacen a alguien «quien administra».</summary>
    public static readonly IReadOnlyList<AccionControlada> Acciones =
        [AccionControlada.EditarReglas, AccionControlada.AdministrarCajas, AccionControlada.ConfigurarTienda];

    /// <summary>Si con esos permisos administra: tiene alguno de <see cref="Acciones"/> en «Puede».</summary>
    public static bool Administra(PermisosDeUsuario permisos) => Acciones.Any(a => permisos.De(a).Nivel == NivelPermiso.Permitido);

    /// <summary>Las cifras del PIN de alguien, según administre o no.</summary>
    public static int CifrasPara(bool administra) => administra ? Cifras : FichasEntrada.CifrasPin;

    /// <summary>
    /// Si quien administra tiene que poner su PIN nuevo antes de cualquier otra cosa: el guardado es de antes de la red cifrada, o el que
    /// tecleó (y resultó bueno) no tiene <see cref="Cifras"/> cifras. A quien no administra no se le pide.
    /// </summary>
    public static bool PorCambiar(bool administra, string guardado, string tecleado) =>
        administra && (Pin.EsDeAntes(guardado) || tecleado.Length != Cifras);

    /// <summary>Lo que se le dice a quien administra y todavía no pone su PIN nuevo, fuera de la caja principal.</summary>
    public const string PonloEnLaPrincipal =
        "Antes de seguir, pon tu PIN nuevo de 6 cifras en la caja principal: entra ahí y la caja te lo pide.";

    /// <summary>El código de <see cref="PonloEnLaPrincipal"/>.</summary>
    public const string CodigoPonloEnLaPrincipal = "pin-nuevo-en-la-principal";

    /// <summary>Lo que se le dice con la sesión abierta en la principal, hasta que lo ponga.</summary>
    public const string PonloAntes = "Antes de seguir, pon tu PIN nuevo de 6 cifras.";

    /// <summary>El código de <see cref="PonloAntes"/>.</summary>
    public const string CodigoPonloAntes = "pon-tu-pin-nuevo";

    /// <summary>
    /// Lo que se le dice a quien administra que entra o autoriza en una caja que todavía habla sin cifrar (el HTTP de la red, auditoría 2,
    /// 2G, decisión 2, b): ahí solo entran los cajeros. La caja de antes lo enseña tal cual.
    /// </summary>
    public const string ActualizaEstaCaja = "Actualiza esta caja para entrar como administrador.";

    /// <summary>El código de <see cref="ActualizaEstaCaja"/>.</summary>
    public const string CodigoActualizaEstaCaja = "actualiza-esta-caja";

    /// <summary>
    /// Lo que se le dice a quien administra que quiere entrar o autorizar sin conexión en una caja que no es la principal: su PIN ya no
    /// viene en la copia (auditoría 2, 2G; el dueño, 2026-12-04).
    /// </summary>
    public const string SinConexionNo = "Sin conexión, quien administra no entra ni autoriza en esta caja: espera a que vuelva la caja principal.";

    /// <summary>
    /// El PIN nuevo de alguien, como lo revisa quien lo pone (la caja, el servicio y <c>pin-usuario</c>): sus cifras según administre o no,
    /// los dos iguales y, si administra y el que tenía es de antes de la red cifrada, distinto de ese. Vacío si está bien.
    /// </summary>
    /// <param name="guardado">El hash que tiene ahora (vacío si no tiene PIN).</param>
    public static string? Revisar(string? pin, string? otraVez, bool administra, string guardado)
    {
        var cifras = CifrasPara(administra);
        if (pin is null || pin.Length != cifras || !pin.All(char.IsAsciiDigit))
            return administra
                ? $"Quien administra usa un PIN de {cifras} cifras."
                : $"El PIN es de {cifras} cifras.";
        if (pin != otraVez)
            return "Los dos PIN no son iguales: escríbelo otra vez.";
        return administra && Pin.EsDeAntes(guardado) && Pin.Verificar(pin, guardado)
            ? "El PIN nuevo tiene que ser distinto del de antes."
            : null;
    }
}
