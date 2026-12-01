using PapeleriaPos.Datos.Central;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Servicio.Central;

/// <summary>
/// El verbo <c>central-codigo</c> (docs/propuestas/central-subida-y-cuadre.md, «El enlace»): en la máquina del central, con el usuario del
/// servicio, genera un código de un solo uso para enlazar una sucursal y lo escribe en la consola, una vez. No hay ruta para generarlo, y
/// el código no va a ningún registro: <c>central.db</c> guarda solo su huella.
/// <code>
/// PapeleriaPos.Servicio central-codigo                         una sucursal nueva
/// PapeleriaPos.Servicio central-codigo --reenlazar &lt;sucursal&gt;   cambiarle la llave a una ya enlazada
/// </code>
/// </summary>
public static class CodigoDeEnlaceDelCentral
{
    public static async Task<int> CorrerAsync(IConfiguration configuracion, string[] argumentos, TextWriter salida, TextWriter errores)
    {
        Guid? reenlaza = null;
        switch (argumentos)
        {
            case []:
                break;
            case [EnlaceDeSucursales.OpcionReenlazar, var sucursal] when Guid.TryParse(sucursal, out var guid):
                reenlaza = guid;
                break;
            default:
                await errores.WriteLineAsync(
                    $"Uso: {EnlaceDeSucursales.Verbo} [{EnlaceDeSucursales.OpcionReenlazar} <sucursal>]. No se generó ningún código.");
                return 2;
        }
        var carpeta = RutasServicio.CarpetaDeDatos(configuracion);
        try
        {
            ModoCentral.PrepararCarpeta(carpeta);
            await CentralDbContext.PrepararAsync(carpeta);
            var (codigo, vence) = await new EnlaceDeSucursales(carpeta, TimeProvider.System).GenerarCodigoAsync(reenlaza);
            await salida.WriteLineAsync(reenlaza is { } sucursal
                ? $"Código para volver a enlazar la sucursal {sucursal} (su llave de ahora deja de servir al usarlo): {codigo}"
                : $"Código para enlazar una sucursal: {codigo}");
            await salida.WriteLineAsync(
                $"Es de un solo uso y vence a las {HoraMexico.ALocal(vence):HH:mm} (hora del centro de México), en {EnlaceDeSucursales.Vigencia.TotalMinutes:0} minutos.");
            return 0;
        }
        catch (InvalidOperationException ex)
        {
            await errores.WriteLineAsync($"{ex.Message} No se generó ningún código.");
            return 1;
        }
    }

    /// <summary>Lo que dice la tienda si se le pide el verbo del central: no arranca el servicio en su lugar.</summary>
    public static string SinVerboEnLaTienda =>
        $"«{EnlaceDeSucursales.Verbo}», «{AvisosDelCentralEnLaConsola.Verbo}» y «{ApartadasEnLaConsola.Verbo}» son del servidor central («{ModoCentral.Clave}»: «{ModoCentral.Nombre}») y esta es la tienda. No se hizo nada.";
}
