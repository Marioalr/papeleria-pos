using PapeleriaPos.Nucleo.Contratos;

namespace PapeleriaPos.Interfaz;

/// <summary>La transición a la red cifrada en Configuración › Cajas (auditoría 2, 2G; docs/propuestas/sesion-y-tls.md, decisión 6).</summary>
public sealed partial class ClienteCaja
{
    /// <summary>En qué va y quién todavía habla sin cifrar. Solo con conexión; con una caja principal de antes, un <see cref="ErrorCaja"/>.</summary>
    public Task<TransicionDeLaRedDto?> TransicionAsync() =>
        _http.GetAsync<TransicionDeLaRedDto>(RutasDeLaTransicion.Estado, espera: TimeSpan.FromSeconds(5));

    /// <summary>Cierra el HTTP de la red antes del plazo, con el PIN de quien entró: a los equipos con la llave de antes se les quita.</summary>
    public Task<LaRedCerradaDto> CerrarLaRedAsync(SolicitudCerrarLaRed solicitud) =>
        _http.PostAsync<LaRedCerradaDto>(RutasDeLaTransicion.Cerrar, solicitud);
}
