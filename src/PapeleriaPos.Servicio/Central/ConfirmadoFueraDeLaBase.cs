using System.Text.Json;

namespace PapeleriaPos.Servicio.Central;

/// <summary>Lo que el central le confirmó a esta PC, guardado fuera de la base.</summary>
/// <param name="Epoca">La época de lo último que confirmó.</param>
/// <param name="Hasta">Hasta dónde le confirmó en esa época.</param>
/// <param name="Anteriores">Las épocas que ya pasaron en esta PC, de la más nueva a la más vieja (a lo más <see cref="ConfirmadoFueraDeLaBase.EpocasQueRecuerda"/>).</param>
public sealed record LoConfirmadoFuera(Guid Epoca, long Hasta, IReadOnlyList<Guid> Anteriores);

/// <summary>
/// Lo que el central confirmó, también fuera de la base (docs/propuestas/central-subida-y-cuadre.md, «Al restaurar un respaldo en la
/// tienda»): en <c>central.confirmado</c>, junto a la base y fuera de sus respaldos. Una copia vieja de la base puesta encima a mano trae su
/// época y su «confirmado» de antes; este archivo no regresa con ella. Antes de mandar nada, si la base dice menos de lo que el central ya
/// confirmó en su época, o su época es una que ya pasó, la base regresó en el tiempo: se sube todo con época nueva, sin borrar nada.
/// <para>
/// Se escribe después de que la base anota lo confirmado: si se corta en medio, este archivo se queda atrás, que nunca da un regreso falso.
/// No lleva nada secreto (solo números y épocas); no sirve en otra PC, que no tiene el enlace.
/// </para>
/// </summary>
public sealed class ConfirmadoFueraDeLaBase(string archivo, ILogger<ConfirmadoFueraDeLaBase> log)
{
    /// <summary>El nombre del archivo, junto a la base.</summary>
    public const string NombreDelArchivo = "central.confirmado";

    /// <summary>Cuántas épocas que ya pasaron recuerda.</summary>
    public const int EpocasQueRecuerda = 50;

    private readonly Lock _candado = new();
    private LoConfirmadoFuera? _leido;
    private bool _cargado;

    /// <summary>El archivo junto a la base de esa ruta.</summary>
    public static string Archivo(string rutaDeLaBase) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rutaDeLaBase))!, NombreDelArchivo);

    /// <summary>Lo guardado, o nada (sin archivo, o uno que no se entiende: se dice en el registro y se escribe de nuevo con la siguiente confirmación).</summary>
    public LoConfirmadoFuera? Leer()
    {
        lock (_candado)
            return LeerAqui();
    }

    private LoConfirmadoFuera? LeerAqui()
    {
        if (_cargado)
            return _leido;
        if (!File.Exists(archivo))
        {
            _cargado = true;
            return null;
        }
        try
        {
            var leido = JsonSerializer.Deserialize<LoConfirmadoFuera>(File.ReadAllBytes(archivo));
            _cargado = true;
            return _leido = leido is { Anteriores: not null } ? leido : null;
        }
        catch (JsonException)
        {
            log.LogWarning("Lo confirmado por el central fuera de la base ({Archivo}) no se entiende: se escribe de nuevo con la siguiente confirmación.", archivo);
            _cargado = true;
            return _leido = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pasajero: no se recuerda y la siguiente vez se vuelve a leer.
            log.LogWarning("Lo confirmado por el central fuera de la base ({Archivo}) no se pudo abrir ahora ({Tipo}).", archivo, ex.GetType().Name);
            throw;
        }
    }

    /// <summary>Anota que el central confirmó hasta <paramref name="hasta"/> en <paramref name="epoca"/> (nunca baja en una época).</summary>
    public void Anotar(Guid epoca, long hasta)
    {
        lock (_candado)
        {
            var antes = LeerAqui();
            LoConfirmadoFuera nuevo;
            if (antes is null)
                nuevo = new LoConfirmadoFuera(epoca, hasta, []);
            else if (antes.Epoca == epoca)
            {
                if (hasta <= antes.Hasta)
                    return;
                nuevo = antes with { Hasta = hasta };
            }
            else
                nuevo = new LoConfirmadoFuera(epoca, hasta, [antes.Epoca, .. antes.Anteriores.Where(e => e != epoca && e != antes.Epoca).Take(EpocasQueRecuerda - 1)]);
            EnlaceConElCentral.EscribirDeUnJalon(archivo, JsonSerializer.SerializeToUtf8Bytes(nuevo));
            (_leido, _cargado) = (nuevo, true);
        }
    }

    /// <summary>
    /// Si la base regresó en el tiempo, por qué (para el registro); nada si no. Regresó si su época es una que ya pasó en esta PC, o si en
    /// su época dice menos confirmado que lo que el central ya le confirmó.
    /// </summary>
    public string? Regreso(Guid epocaDeLaBase, long confirmadoDeLaBase)
    {
        if (Leer() is not { } fuera)
            return null;
        if (fuera.Epoca == epocaDeLaBase && confirmadoDeLaBase < fuera.Hasta)
            return $"la base dice que el central le confirmó hasta el cambio {confirmadoDeLaBase} y el central ya le había confirmado hasta el {fuera.Hasta}";
        if (fuera.Epoca != epocaDeLaBase && fuera.Anteriores.Contains(epocaDeLaBase))
            return $"la base es de la época {epocaDeLaBase}, que ya pasó en esta PC";
        return null;
    }
}
