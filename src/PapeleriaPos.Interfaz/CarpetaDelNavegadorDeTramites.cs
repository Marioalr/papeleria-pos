namespace PapeleriaPos.Interfaz;

/// <summary>
/// La carpeta de datos del navegador del panel de los trámites (2026-12-08, PR #379). El panel tiene su propio navegador, aparte del de
/// la página de la caja: con el de la caja, crear el panel truena siempre (0x8007139F), aun sin perfil propio ni InPrivate (medido en
/// Windows; docs/tramites.md, «El panel tiene su propio navegador»). Aquí vive lo de ese navegador: su perfil «Tramites» es InPrivate
/// (lo de la página queda en memoria), y en la carpeta solo quedan archivos del navegador. Es del usuario de Windows de la caja (bajo
/// %LocalAppData%, como los documentos de los trámites) y se vacía entera al abrir la caja, antes de que haya panel.
/// </summary>
public static class CarpetaDelNavegadorDeTramites
{
    /// <summary>
    /// Donde vive: junto a la de los documentos de los trámites (<see cref="ArchivosDeTramites.CarpetaDeLaPc"/>), no dentro (ahí cada
    /// carpeta es un trámite). Fija: nunca sale de la configuración.
    /// </summary>
    public static string DeLaPc => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PapeleriaPos", "tramites-navegador");

    /// <summary>Lo que se aparta para borrarlo: «tramites-navegador.borrando-…», junto a ella.</summary>
    private const string Apartada = ".borrando-";

    /// <summary>
    /// Al abrir la caja: la vacía entera o la deja entera, nunca a medias (un navegador que abriera una carpeta a medio borrar podría
    /// no arrancar). Primero la aparta con otro nombre: si algo la tiene abierta (un navegador que quedó de la caja de antes, la que
    /// esta reemplazó al abrir), no se puede apartar y se deja como está, para la siguiente vez. Lo apartado se borra sin seguir
    /// vínculos (un vínculo se quita, no lo que apunta). También lo que quedó apartado de antes. Nunca truena.
    /// </summary>
    /// <param name="carpeta">La carpeta (en la caja, <see cref="DeLaPc"/>; en las pruebas, una temporal).</param>
    /// <returns>Qué pasó, para el registro de la caja: nunca lleva nada de un cliente.</returns>
    public static string? VaciarAlArrancar(string carpeta)
    {
        carpeta = Path.TrimEndingDirectorySeparator(Path.GetFullPath(carpeta));
        var padre = Path.GetDirectoryName(carpeta);
        if (padre is null)
            return null;
        string? dijo = null;
        if (Directory.Exists(carpeta))
        {
            var apartada = carpeta + Apartada + Guid.NewGuid().ToString("N");
            try
            {
                Directory.Move(carpeta, apartada);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                dijo = $"Trámites: la carpeta del navegador del panel sigue en uso ({ex.GetType().Name}); se deja entera y se vacía la próxima vez.";
            }
        }
        // Lo apartado, ahora y de antes. Si ni se puede leer la carpeta de arriba, no se detiene la caja: se intenta la próxima vez.
        const string NoSeBorro = "Trámites: no se pudo borrar todo lo apartado del navegador del panel; se intenta la próxima vez.";
        try
        {
            if (Directory.Exists(padre))
            {
                foreach (var apartada in Directory.EnumerateDirectories(padre, Path.GetFileName(carpeta) + Apartada + "*"))
                {
                    if (!BorrarSinSeguirVinculos(apartada))
                        dijo ??= NoSeBorro;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            dijo ??= NoSeBorro;
        }
        return dijo;
    }

    /// <summary>Borra la carpeta y lo de adentro; un vínculo (de carpeta o de archivo) se quita sin entrar a lo que apunta.</summary>
    private static bool BorrarSinSeguirVinculos(string carpeta)
    {
        try
        {
            var info = new DirectoryInfo(carpeta);
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                info.Delete();
                return true;
            }
            var todo = true;
            foreach (var dentro in info.EnumerateFileSystemInfos())
            {
                if (dentro is DirectoryInfo sub)
                {
                    todo &= BorrarSinSeguirVinculos(sub.FullName);
                    continue;
                }
                try
                {
                    if (dentro.Attributes.HasFlag(FileAttributes.ReadOnly))
                        dentro.Attributes &= ~FileAttributes.ReadOnly;
                    dentro.Delete();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    todo = false;
                }
            }
            if (todo)
                info.Delete();
            return todo;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
