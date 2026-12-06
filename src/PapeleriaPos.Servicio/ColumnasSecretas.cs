using PapeleriaPos.Nucleo.Telegram;
using PapeleriaPos.Nucleo.Turnos;
using PapeleriaPos.Nucleo.Usuarios;

namespace PapeleriaPos.Servicio;

/// <summary>
/// Las columnas de la base del POS que guardan un secreto, en un solo lugar (revisión del #356, C1): lo que saca renglones de la base a
/// un archivo (el Excel de <see cref="RescateDeLaBase"/>) nunca escribe su valor. Con tiempo, la huella de un PIN de 4 o 6 cifras es el
/// PIN mismo, y la huella de la llave de una caja es con lo que la caja entra.
/// <para>
/// Toda columna cuyo nombre parece de un secreto (<see cref="LoQueEsSecreto.PorSuNombre"/>) está en una de las dos listas: o es
/// secreta, o se anotó por qué no lo es. Una columna nueva que parezca secreta y no esté anotada se trata como secreta, y la prueba
/// <c>ColumnasSecretasTests</c> falla hasta que se clasifique (corre sobre la base que dejan las migraciones).
/// </para>
/// </summary>
public static class ColumnasSecretas
{
    /// <summary>«Tabla.Columna» de cada secreto.</summary>
    private static readonly HashSet<string> Secretas = new(StringComparer.OrdinalIgnoreCase)
    {
        // La huella del PIN de cada usuario.
        $"Usuarios.{nameof(Usuario.PinHash)}",
        // La huella de la llave del equipo dado de alta como cada caja.
        $"Cajas.{nameof(Caja.LlaveHuella)}",
        // El código de 6 cifras para ligar un chat de Telegram a un usuario (vale 10 minutos).
        $"CodigosVinculacion.{nameof(CodigoVinculacion.Codigo)}",
    };

    /// <summary>Las que se llaman como un secreto y no lo son, y qué guardan.</summary>
    private static readonly Dictionary<string, string> NoLoSon = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sucursales.Clave"] = "la clave corta de la sucursal",
        ["Productos.ClaveSat"] = "la clave del SAT del producto",
        ["Productos.ClaveUnidadSat"] = "la clave de unidad del SAT",
        ["CodigosBarras.Codigo"] = "el código de barras",
        ["MensajesTelegram.Clave"] = "para no repetir la misma alerta",
        ["LigasProveedor.Clave"] = "la clave del producto en el proveedor",
        ["ComprasConteo.Codigo"] = "el código que se contó al recibir",
        ["TarjetasDePrecio.Codigo"] = "el código de la tarjeta de precio",
        ["TraspasosRenglones.Codigo"] = "el código del renglón del traspaso",
        ["Avisos.Clave"] = "qué aviso es",
        ["ServiciosDeImpresion.Clave"] = "la clave del servicio de impresión",
        ["PorSubir.Llave"] = "la llave del registro que espera subir al central",
    };

    /// <summary>Si el valor de esta columna nunca se escribe: está anotada como secreta, o parece secreta y no se anotó que no lo es.</summary>
    public static bool EsSecreta(string tabla, string columna)
    {
        var nombre = $"{tabla}.{columna}";
        return Secretas.Contains(nombre) || (LoQueEsSecreto.PorSuNombre(columna) && !NoLoSon.ContainsKey(nombre));
    }

    /// <summary>Si se clasificó a mano (para la prueba: toda columna que parece secreta tiene que estarlo).</summary>
    public static bool Anotada(string tabla, string columna) => Secretas.Contains($"{tabla}.{columna}") || NoLoSon.ContainsKey($"{tabla}.{columna}");

    /// <summary>Las anotadas, secretas o no (para la prueba: cada una tiene que existir en la base).</summary>
    public static IEnumerable<string> Anotadas => Secretas.Concat(NoLoSon.Keys);

    /// <summary>Lo que va en el lugar del valor de una columna secreta.</summary>
    public const string NoSeMuestra = "(no se muestra)";

    /// <summary>En un renglón cambiado, si el secreto también cambió: solo se dice eso.</summary>
    public const string CambioNoSeMuestra = "(cambió; no se muestra)";
}
