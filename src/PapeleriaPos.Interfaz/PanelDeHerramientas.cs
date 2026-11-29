namespace PapeleriaPos.Interfaz;

/// <summary>Lo que hay en el portapapeles cuando se abre el panel: se enseña arriba, y «Quitar fondo» necesita una imagen.</summary>
public enum LoCopiado
{
    Nada,
    Imagen,

    /// <summary>Un texto, un archivo que no es imagen.</summary>
    Otro,
}

/// <summary>Un renglón del panel: su tecla (la letra fija, o Enter y Supr para terminar y cancelar una junta), su nombre y una ayuda.</summary>
public sealed record HerramientaDelPanel(string Id, string Tecla, string Nombre, string Ayuda, bool Apagada = false, bool Peligro = false);

/// <summary>
/// El panel de herramientas (docs/propuestas/quitar-fondo-interfaz.md, «El panel»; pedido por el dueño el 2026-11-28): un solo atajo,
/// <c>Ctrl+Alt+H</c>, abre la lista, y cada herramienta tiene una letra fija que se ve en pantalla. Lo que se enseña según cómo va la
/// junta y lo que hay copiado; la ventana de Windows (PanelDeHerramientas de la caja) solo lo pinta y pasa las teclas.
/// </summary>
public static class HerramientasDelPanel
{
    public const string Juntar = "juntar", Terminar = "terminar", CancelarJunta = "cancelar-junta", VerJuntadas = "ver-juntadas", Fondo = "fondo";

    /// <summary>El atajo, como se escribe en los avisos.</summary>
    public const string Atajo = "Ctrl+Alt+H";

    /// <param name="ventanitaAbierta">
    /// La ventanita de juntar sigue abierta (minimizada o detrás): solo se ofrece regresar a ella, sin «empezar de nuevo», que borraría lo
    /// que lleva.
    /// </param>
    public static IReadOnlyList<HerramientaDelPanel> Lista(EstadoDeLaJunta junta, int juntadas, LoCopiado copiado, bool ventanitaAbierta = false)
    {
        var lista = new List<HerramientaDelPanel>();
        switch (junta)
        {
            case EstadoDeLaJunta.Juntando:
                lista.Add(new(Terminar, "Enter", $"Terminar de juntar · {Cuantas(juntadas)}",
                    juntadas == 0 ? "No has copiado ninguna todavía" : "Abre la ventanita con el tamaño y la hoja"));
                lista.Add(new(CancelarJunta, "Supr", "Cancelar la junta",
                    juntadas == 0 ? "Deja de juntar" : $"Se {(juntadas == 1 ? "borra la juntada" : $"borran las {juntadas} juntadas")}", Peligro: true));
                break;
            case EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas when juntadas > 0 && ventanitaAbierta:
                lista.Add(new(VerJuntadas, "V", $"Regresar a las juntadas · {Cuantas(juntadas)}", "La ventanita minimizada, como la dejaste"));
                break;
            case EstadoDeLaJunta.Juntadas or EstadoDeLaJunta.Copiadas when juntadas > 0:
                lista.Add(new(VerJuntadas, "V", $"Ver las juntadas · {Cuantas(juntadas)}", "La ventanita de hace un rato, para copiarlas otra vez"));
                lista.Add(new(Juntar, "J", "Juntar imágenes para Word", "Empieza de nuevo: las de hace un rato se borran"));
                break;
            default:
                lista.Add(new(Juntar, "J", "Juntar imágenes para Word", "Copia varias en WhatsApp y pégalas juntas"));
                break;
        }
        lista.Add(copiado == LoCopiado.Imagen
            ? new(Fondo, "F", "Quitar fondo", "A la imagen copiada: fondo blanco para documentos")
            : new(Fondo, "F", "Quitar fondo", "Copia una foto en WhatsApp primero", Apagada: true));
        return lista;
    }

    /// <summary>
    /// La que sale elegida al abrir: terminar, si se está juntando (así se termina con el atajo y Enter); si no, la última que se usó en
    /// esta caja, si se puede; si no, la primera que se pueda.
    /// </summary>
    public static int ElegidaAlAbrir(IReadOnlyList<HerramientaDelPanel> lista, string? ultima)
    {
        var terminar = Indice(lista, h => h.Id == Terminar);
        if (terminar >= 0)
            return terminar;
        var esa = Indice(lista, h => h.Id == ultima && !h.Apagada);
        if (esa >= 0)
            return esa;
        return Math.Max(0, Indice(lista, h => !h.Apagada));
    }

    /// <summary>
    /// La herramienta de una tecla (sin importar mayúsculas): su letra, o Enter (la elegida), o Supr (cancelar la junta). Null si la tecla
    /// no es de nadie o la herramienta está apagada.
    /// </summary>
    public static HerramientaDelPanel? PorTecla(IReadOnlyList<HerramientaDelPanel> lista, string tecla, int elegida)
    {
        HerramientaDelPanel? h = tecla switch
        {
            "Enter" => elegida >= 0 && elegida < lista.Count ? lista[elegida] : null,
            "Delete" => lista.FirstOrDefault(x => x.Id == CancelarJunta),
            _ when tecla.Length == 1 => lista.FirstOrDefault(x => x.Tecla.Length == 1 && string.Equals(x.Tecla, tecla, StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
        return h is { Apagada: false } ? h : null;
    }

    /// <summary>Con las flechas: la siguiente (o la anterior) que se pueda elegir, dando la vuelta.</summary>
    public static int Mover(IReadOnlyList<HerramientaDelPanel> lista, int elegida, int paso)
    {
        if (lista.Count == 0)
            return 0;
        var i = elegida;
        for (var vuelta = 0; vuelta < lista.Count; vuelta++)
        {
            i = ((i + paso) % lista.Count + lista.Count) % lista.Count;
            if (!lista[i].Apagada)
                return i;
        }
        return elegida;
    }

    /// <summary>Lo de arriba del panel: «Imagen · 1080 × 1350», «Texto (no es imagen)» o «Nada».</summary>
    public static string TextoDelPortapapeles(LoCopiado copiado, int anchoPx = 0, int altoPx = 0) => copiado switch
    {
        LoCopiado.Imagen when anchoPx > 0 => $"Imagen · {anchoPx} × {altoPx}",
        LoCopiado.Imagen => "Imagen",
        LoCopiado.Otro => "Texto u otra cosa (no es imagen)",
        _ => "Nada",
    };

    private static string Cuantas(int n) => n == 1 ? "1 imagen" : $"{n} imágenes";

    private static int Indice(IReadOnlyList<HerramientaDelPanel> lista, Func<HerramientaDelPanel, bool> cual)
    {
        for (var i = 0; i < lista.Count; i++)
            if (cual(lista[i]))
                return i;
        return -1;
    }
}
