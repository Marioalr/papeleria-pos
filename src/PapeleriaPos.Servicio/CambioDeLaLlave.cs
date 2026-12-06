using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace PapeleriaPos.Servicio;

/// <summary>
/// <c>PapeleriaPos.Servicio.exe cambiar-llave</c> (auditoría 2, 2G, paso 8; docs/propuestas/sesion-y-tls.md, «un cambio de llave firmado
/// por la anterior»): un cambio planeado de la llave del servicio en la caja principal, sin dar de alta otra vez cada equipo. La de ahora
/// pasa a <c>pos.llave.anterior</c> y se hace una nueva (<see cref="LlaveDelServicio.Cambiar"/>); al arrancar otra vez, el servicio usa la
/// nueva y, en la identidad versión 2, la firma con la de antes: cada caja y cada celular que ya habla cifrado la aprende solo al
/// conectarse. Lo corre un administrador en la caja principal, como <c>pin-usuario</c>.
/// <para>
/// No sirve si la de antes se filtró (esa firma ya no prueba nada): entonces todos los equipos se dan de alta otra vez. Mientras la
/// transición a la red cifrada siga abierta, no se cambia: los equipos con la llave de antes hablan por HTTP y no aprenderían la nueva. Y
/// solo se guarda la anterior: un segundo cambio antes de <see cref="EntreCambios"/> dejaría sin conectar a los equipos que no se han
/// conectado desde el primero.
/// </para>
/// </summary>
public static class CambioDeLaLlave
{
    public const string Verbo = "cambiar-llave";

    public const string Uso = "Uso: PapeleriaPos.Servicio.exe cambiar-llave. La llave es la del servicio (junto a la base de su configuración).";

    /// <summary>Lo menos que pasa entre un cambio y el siguiente: lo que tarda la transición, para que cada equipo se conecte una vez.</summary>
    public static readonly TimeSpan EntreCambios = TransicionDeLaRed.Plazo;

    /// <param name="cadena">La conexión a la base del servicio, como la arma su configuración.</param>
    /// <param name="args">Lo que viene después de <c>cambiar-llave</c>: nada.</param>
    /// <returns>El código de salida: 0 si quedó, 1 si no (sin cambiar nada).</returns>
    public static int Correr(string cadena, IReadOnlyList<string> args, TimeProvider reloj, TextWriter salida, TextWriter errores)
    {
        if (args.Count > 0)
        {
            errores.WriteLine(Uso);
            return 1;
        }
        var laBase = Path.GetFullPath(new SqliteConnectionStringBuilder(cadena).DataSource);
        var archivo = LlaveDelServicio.Archivo(laBase);
        if (!File.Exists(archivo))
        {
            errores.WriteLine($"Esta PC todavía no tiene la llave del servicio ({archivo}; se hace al arrancarlo): no hay nada que cambiar.");
            return 1;
        }
        var ahora = reloj.GetUtcNow().UtcDateTime;
        switch (new TransicionDeLaRed(TransicionDeLaRed.Archivo(laBase)).EtapaA(ahora))
        {
            case TransicionDeLaRed.Etapa.SinEmpezar:
                errores.WriteLine("El servicio todavía no arranca con esta versión (no ha revisado la red cifrada): arráncalo una vez y vuelve a correr "
                                  + "cambiar-llave. No se cambió nada.");
                return 1;
            case TransicionDeLaRed.Etapa.Abierta:
                errores.WriteLine("Todavía hay equipos que pueden hablar por HTTP con la llave de antes (la transición a la red cifrada no se ha "
                                  + "cerrado): no aprenderían la llave nueva. Ciérrala primero en Configuración › Cajas. No se cambió nada.");
                return 1;
        }
        var anterior = LlaveDelServicio.ArchivoAnterior(archivo);
        if (File.Exists(anterior) && ahora - File.GetLastWriteTimeUtc(anterior) is var desde && desde < EntreCambios)
        {
            var cuando = File.GetLastWriteTimeUtc(anterior).ToLocalTime();
            errores.WriteLine($"La llave ya se cambió el {cuando.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}: un equipo que no se "
                              + "ha conectado desde entonces solo conoce la de antes, y con otro cambio ya no aprendería la nueva. Se puede cambiar "
                              + $"otra vez desde el {cuando.Add(EntreCambios).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}. No se cambió nada.");
            return 1;
        }
        try
        {
            LlaveDelServicio.Cambiar(archivo);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            errores.WriteLine($"No se pudo cambiar la llave del servicio ({ex.GetType().Name}): la de ahora no se deja leer aquí, o no se pudo "
                              + "escribir junto a la base. No se cambió nada.");
            return 1;
        }
        salida.WriteLine("Listo: la llave nueva del servicio se usa al arrancarlo otra vez (Restart-Service PapeleriaPos). Cada caja y cada "
                         + "celular que ya habla cifrado la aprende solo al conectarse, firmada con la de antes; uno que no se conecte antes del "
                         + "siguiente cambio se da de alta otra vez.");
        return 0;
    }
}
