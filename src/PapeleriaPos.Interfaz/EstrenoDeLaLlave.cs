using PapeleriaPos.Nucleo.Contratos;
using PapeleriaPos.Nucleo.Turnos;

namespace PapeleriaPos.Interfaz;

/// <summary>
/// El cambio de llave de esta caja en su primera conexión cifrada (auditoría 2, A6-12; docs/propuestas/sesion-y-tls.md, decisión 2, a):
/// la de antes pudo verse en el Wi-Fi. En dos pasos que aguantan un corte: la caja hace una llave nueva y la guarda junto a la de ahora;
/// con la de ahora le pide al servicio que la acepte; y confirma usando la nueva. Solo entonces la de antes muere. Las otras cajas lo
/// hacen por TLS; la ventana de la caja principal, por <c>localhost</c>.
/// </summary>
public static class EstrenoDeLaLlave
{
    /// <summary>Lo más que espera cada paso: el primero puede ser la primera conexión TLS del programa.</summary>
    public static readonly TimeSpan Espera = TimeSpan.FromSeconds(3) + RedCaja.Saludo;

    /// <summary>
    /// Si a esta caja le falta estrenar: la ventana de Windows dada de alta, con una llave de antes, y que sepa con quién habla (en esta
    /// misma PC, o con la llave del servicio guardada para fijarla en TLS).
    /// </summary>
    public static bool Falta(ConexionCaja conexion) =>
        conexion is { PideAlta: true, CajaId: not null, Llave: not null, LlaveNueva: false, SimularSinConexion: false }
        && (conexion.ServicioEsEstaPc || conexion.LlaveDelServicio is not null);

    /// <summary>
    /// Estrena la llave si falta. Si no se puede ahora (sin conexión, una caja principal sin la red cifrada), un <see cref="ErrorCaja"/>
    /// y se intenta en otro latido; la de ahora sigue sirviendo.
    /// </summary>
    /// <param name="espera">
    /// Lo más que espera cada uno de los tres pasos; si no se da, <see cref="Espera"/>. En la caja nadie lo da: solo las pruebas, las que no
    /// tratan del plazo (un runner lento no las tira) y las que lo prueban con uno corto.
    /// </param>
    /// <returns>El tipo de equipo con que quedó, o vacío si no faltaba.</returns>
    public static async Task<TipoEquipo?> EstrenarAsync(Transporte http, ConexionCaja conexion, TimeSpan? espera = null)
    {
        // Uno a la vez: el latido también lo empiezan LatirYa y la franja, y dos estrenos a la vez mandaban el primer paso del segundo con
        // la llave de antes, que el primero ya había cambiado. Quien espera ve si todavía falta.
        await conexion.UnEstreno.WaitAsync();
        try
        {
            return await EstrenarYaAsync(http, conexion, espera ?? Espera);
        }
        finally
        {
            conexion.UnEstreno.Release();
        }
    }

    private static async Task<TipoEquipo?> EstrenarYaAsync(Transporte http, ConexionCaja conexion, TimeSpan plazo)
    {
        if (!Falta(conexion))
            return null;
        var caja = conexion.CajaId!.Value;
        var destino = Destino(conexion);
        // Una nueva que quedó a medias: si ya sirve, el servicio la estrenó y aquí no se alcanzó a guardar. Si no la conoce, se empieza otra
        // vez con una nueva. Con cualquier otra respuesta (sin conexión, el servicio arrancando u ocupado, algo que no se entiende) la
        // pendiente se queda y se vuelve a preguntar en el siguiente latido (revisión de la app #47, C1). Si el servicio ya la estrenó y se
        // perdió su respuesta, es la única que sirve: cambiarla por otra mandaría el primer paso con la de antes, que ya murió, y la caja
        // quedaría fuera hasta darla de alta otra vez con el PIN de quien administra.
        if (conexion.LlavePorEstrenar is { } pendiente && await LaPendienteAsync(http, conexion, pendiente, destino, plazo) is { } yaEstaba)
            return yaEstaba;
        var nueva = LlaveCaja.Nueva();
        conexion.LlavePorEstrenar = nueva;
        await GuardarAsync(conexion);
        // Con su llave dicha (conLlave): es el paso del estreno, no una petición de la caja que Transporte repita si el servicio no la conoce.
        await http.PostAsync<object>(RutasDeLaRedCifrada.LlaveNueva(caja), new SolicitudLlaveNueva(LlaveCaja.HuellaSinTipo(nueva)),
            sinRespuesta: true, servicio: destino, espera: plazo, conLlave: conexion.Llave);
        var estrenada = await http.PostAsync<LlaveEstrenadaDto>(RutasDeLaRedCifrada.ConfirmarLlaveNueva(caja), null, servicio: destino,
            espera: plazo, conLlave: nueva);
        await QuedoAsync(conexion, nueva, estrenada.Tipo);
        return estrenada.Tipo;
    }

    /// <summary>
    /// La llave pendiente, si ya sirve: el servicio la estrenó y aquí no se alcanzó a guardar (la respuesta del segundo paso se perdió).
    /// Entonces queda como la de la caja y regresa el tipo de equipo. Vacío si el servicio no la conoce (401 <c>caja-sin-alta</c>): la
    /// pendiente no se toca aquí. Con cualquier otra respuesta, su <see cref="ErrorCaja"/>, y la pendiente también se queda.
    /// </summary>
    private static async Task<TipoEquipo?> LaPendienteAsync(Transporte http, ConexionCaja conexion, string pendiente, Uri destino, TimeSpan plazo)
    {
        try
        {
            var equipos = await http.GetAsync<List<EquipoDeCajaDto>>(RutasDeLaRedCifrada.Equipos, servicio: destino, espera: plazo, conLlave: pendiente);
            var tipo = equipos?.FirstOrDefault(e => e.CajaId == conexion.CajaId)?.Tipo ?? TipoEquipo.Caja;
            await QuedoAsync(conexion, pendiente, tipo);
            return tipo;
        }
        catch (ErrorCaja ex) when (NoLaConoce(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Una petición de esta caja recibió 401 <c>caja-sin-alta</c> con <paramref name="rechazada"/>, que era la llave de la caja cuando salió
    /// (<see cref="Transporte"/>). Antes de llevar al alta: se espera a que termine el estreno que vaya (a lo más <paramref name="tope"/>),
    /// y si la llave de la caja ya es otra, el 401 era para la de antes. Si sigue siendo esa y quedó una pendiente (la respuesta del
    /// segundo paso se perdió), se pregunta solo por ella, como al empezar el estreno (<see cref="LaPendienteAsync"/>): sin llave nueva ni
    /// primer paso, y si el servicio no la conoce, se queda como está.
    /// </summary>
    /// <returns>true si la llave de la caja ya no es <paramref name="rechazada"/>: la petición puede ir otra vez, una sola, con la de ahora.</returns>
    /// <exception cref="ErrorCaja">
    /// El estreno no terminó en <paramref name="tope"/> («no contestó a tiempo», como el plazo de la petición), o la pregunta por la
    /// pendiente no tuvo respuesta (la suya).
    /// </exception>
    internal static async Task<bool> YaEsOtraAsync(Transporte http, ConexionCaja conexion, string rechazada, TimeSpan tope)
    {
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        // El plazo de la petición ya se fue en su 401: termina como cualquiera que no contestó a tiempo.
        if (tope < TimeSpan.Zero || !await conexion.UnEstreno.WaitAsync(tope))
            throw Transporte.NoContestoATiempo();
        try
        {
            if (conexion.Llave != rechazada)
                return true;
            if (!Falta(conexion) || conexion.LlavePorEstrenar is not { } pendiente)
                return false;
            var queda = tope - reloj.Elapsed;
            if (queda <= TimeSpan.Zero)
                throw Transporte.NoContestoATiempo();
            return await LaPendienteAsync(http, conexion, pendiente, Destino(conexion), queda) is not null;
        }
        finally
        {
            conexion.UnEstreno.Release();
        }
    }

    /// <summary>A dónde va el estreno: a esta misma PC por <c>localhost</c>, o a la caja principal por TLS.</summary>
    private static Uri Destino(ConexionCaja conexion) => conexion.ServicioEsEstaPc ? conexion.Servicio : conexion.Cifrada(conexion.Servicio);

    /// <summary>
    /// El servicio no conoce esa llave: 401 con <c>caja-sin-alta</c> (<c>SeguridadCajas</c>). Solo así se tira una pendiente; olvidarla es
    /// lo único de aquí que no se deshace.
    /// </summary>
    private static bool NoLaConoce(ErrorCaja ex) => ex is { Estado: 401, Codigo: "caja-sin-alta" };

    private static async Task QuedoAsync(ConexionCaja conexion, string nueva, TipoEquipo tipo)
    {
        conexion.Llave = nueva;
        conexion.LlavePorEstrenar = null;
        conexion.LlaveNueva = true;
        conexion.YaHabloTls |= !conexion.ServicioEsEstaPc;
        conexion.ComoCelular = tipo == TipoEquipo.Celular;
        await GuardarAsync(conexion);
    }

    private static Task GuardarAsync(ConexionCaja conexion) => conexion.AlGuardar?.Invoke(conexion) ?? Task.CompletedTask;
}
