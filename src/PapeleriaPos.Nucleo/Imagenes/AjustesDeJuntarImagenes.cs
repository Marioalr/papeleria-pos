using System.Text.Json.Serialization;

namespace PapeleriaPos.Nucleo.Imagenes;

/// <summary>Unos márgenes que el dueño guardó con nombre («Normal», «Estrecho»), en cm.</summary>
public sealed record MargenesConNombre(string Nombre, double Arriba, double Abajo, double Izquierda, double Derecha);

/// <summary>
/// Lo que la ventanita de «Juntar imágenes para Word» recuerda en cada caja: la siguiente vez abre igual. Cada modo guarda su número
/// (cambiar de Medidas a En hojas y regresar no pierde los 5 cm).
/// </summary>
/// <remarks>
/// «Medidas» (el dueño, 2026-12-09) es uno solo en la ventanita, con el alto y el ancho: según cuál se escribió, <see cref="Modo"/> es
/// <see cref="ModoDelTamano.Alto"/>, <see cref="ModoDelTamano.Ancho"/> o <see cref="ModoDelTamano.AltoYAncho"/>. Los ajustes guardados
/// antes, con Alto o Ancho, abren igual.
/// </remarks>
public sealed record AjustesDeJuntarImagenes
{
    public ModoDelTamano Modo { get; init; } = ModoDelTamano.Alto;
    public double Alto { get; init; } = 5;
    public double Ancho { get; init; } = 8;
    public int Hojas { get; init; } = 1;
    public TamanoDeHoja Tamano { get; init; } = TamanoDeHoja.Carta;
    public bool Horizontal { get; init; }
    public double MargenArriba { get; init; } = 2.5;
    public double MargenAbajo { get; init; } = 2.5;
    public double MargenIzquierda { get; init; } = 3;
    public double MargenDerecha { get; init; } = 3;
    public double Separacion { get; init; } = 0.3;
    public bool LineasDeCorte { get; init; }
    public bool BlancoYNegro { get; init; }

    /// <summary>En «Por hoja»: cuántas en cada hoja (1, la hoja completa).</summary>
    public int PorHoja { get; init; } = 1;

    /// <summary>En «Por hoja» y en hoja completa: girar las que así salen más grandes (una foto acostada en una hoja vertical).</summary>
    public bool Girar { get; init; } = true;

    /// <summary>En «En hojas»: repartidas en las hojas, cada una lo más grande que cabe (en vez de todas del mismo alto).</summary>
    public bool HojaCompleta { get; init; }

    /// <summary>Cuál de las medidas se usó la última vez: con ella regresa «Medidas» después de En hojas o Por hoja.</summary>
    public ModoDelTamano ModoDeLasMedidas { get; init; } = ModoDelTamano.Alto;

    /// <summary>Si <paramref name="modo"/> es uno de los de «Medidas» (alto, ancho, o los dos).</summary>
    public static bool EsDeMedidas(ModoDelTamano modo) => modo is ModoDelTamano.Alto or ModoDelTamano.Ancho or ModoDelTamano.AltoYAncho;

    /// <summary>
    /// «Medidas» con lo escrito: el alto, el ancho, o los dos (justo de esa medida). Sin ninguno, igual que antes (no hay acomodo que
    /// enseñar). Recuerda las medidas y cuál se usó.
    /// </summary>
    public AjustesDeJuntarImagenes ConMedidas(double? alto, double? ancho)
    {
        var modo = (alto, ancho) switch
        {
            ({ }, { }) => ModoDelTamano.AltoYAncho,
            (null, { }) => ModoDelTamano.Ancho,
            ({ }, null) => ModoDelTamano.Alto,
            _ => EsDeMedidas(Modo) ? Modo : ModoDeLasMedidas,
        };
        return this with { Modo = modo, ModoDeLasMedidas = modo, Alto = alto ?? Alto, Ancho = ancho ?? Ancho };
    }

    /// <summary>Los márgenes con nombre de esta caja (el dueño, 2026-11-29): se eligen de una lista y se guardan o borran ahí mismo.</summary>
    public IReadOnlyList<MargenesConNombre> MargenesGuardados { get; init; } = MargenesDeFabrica;

    /// <summary>Los de Word en español: Normal (2.5 arriba y abajo, 3 a los lados) y Estrecho (1.27 en todos).</summary>
    public static readonly IReadOnlyList<MargenesConNombre> MargenesDeFabrica =
    [
        new("Normal", 2.5, 2.5, 3, 3),
        new("Estrecho", 1.27, 1.27, 1.27, 1.27),
    ];

    public const int MaximoDeMargenesGuardados = 12;

    public const int LargoDelNombre = 30;

    /// <summary>El nombre de los últimos que se eligieron o guardaron: si dos guardados miden igual, sale elegido ese.</summary>
    public string? NombreDeMargenes { get; init; }

    /// <summary>Los guardados que son justo los de ahora (al décimo de milímetro), si hay; con dos iguales, el de <see cref="NombreDeMargenes"/>.</summary>
    [JsonIgnore]
    public MargenesConNombre? MargenesElegidos
    {
        get
        {
            var iguales = MargenesGuardados.Where(m =>
                Igual(m.Arriba, MargenArriba) && Igual(m.Abajo, MargenAbajo) && Igual(m.Izquierda, MargenIzquierda) && Igual(m.Derecha, MargenDerecha)).ToList();
            return iguales.FirstOrDefault(m => m.Nombre == NombreDeMargenes) ?? iguales.FirstOrDefault();
        }
    }

    private static bool Igual(double a, double b) => Math.Abs(a - b) < 0.005;

    public AjustesDeJuntarImagenes ConMargenes(MargenesConNombre m) =>
        this with { MargenArriba = m.Arriba, MargenAbajo = m.Abajo, MargenIzquierda = m.Izquierda, MargenDerecha = m.Derecha, NombreDeMargenes = m.Nombre };

    /// <summary>Guarda los márgenes de ahora con <paramref name="nombre"/>; si ya hay uno con ese nombre, lo cambia. Sin nombre, nada.</summary>
    public AjustesDeJuntarImagenes GuardarMargenes(string? nombre)
    {
        var limpio = (nombre ?? "").Trim();
        if (limpio.Length == 0)
            return this;
        if (limpio.Length > LargoDelNombre)
            limpio = limpio[..LargoDelNombre].TrimEnd();
        var nuevo = new MargenesConNombre(limpio, MargenArriba, MargenAbajo, MargenIzquierda, MargenDerecha);
        var lista = MargenesGuardados.ToList();
        var donde = lista.FindIndex(m => string.Equals(m.Nombre, limpio, StringComparison.CurrentCultureIgnoreCase));
        if (donde >= 0)
            lista[donde] = nuevo;
        else if (lista.Count < MaximoDeMargenesGuardados)
            lista.Add(nuevo);
        else
            return this;
        return this with { MargenesGuardados = lista, NombreDeMargenes = limpio };
    }

    /// <summary>Quita los de ese nombre. Si ya no queda ninguno, regresan los de fábrica (la lista nunca se queda vacía).</summary>
    public AjustesDeJuntarImagenes BorrarMargenes(string nombre)
    {
        var quedan = MargenesGuardados.Where(m => !string.Equals(m.Nombre, nombre, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return this with { MargenesGuardados = quedan.Count > 0 ? quedan : MargenesDeFabrica };
    }

    [JsonIgnore]
    public Hoja Hoja => Imagenes.Hoja.De(Tamano, Horizontal, MargenArriba, MargenAbajo, MargenIzquierda, MargenDerecha);

    /// <summary>El número del modo de ahora: cm en Alto y Ancho (el alto con los dos), hojas en En hojas, imágenes en Por hoja.</summary>
    [JsonIgnore]
    public double Valor => Modo switch
    {
        ModoDelTamano.Ancho => Ancho,
        ModoDelTamano.EnHojas => Hojas,
        ModoDelTamano.PorHoja => PorHoja,
        _ => Alto,
    };

    public AjustesDeJuntarImagenes ConValor(double valor) => Modo switch
    {
        ModoDelTamano.Ancho => this with { Ancho = valor },
        ModoDelTamano.EnHojas => this with { Hojas = Math.Max(1, (int)Math.Round(valor, MidpointRounding.AwayFromZero)) },
        ModoDelTamano.PorHoja => this with { PorHoja = Math.Max(1, (int)Math.Round(valor, MidpointRounding.AwayFromZero)) },
        _ => this with { Alto = valor },
    };

    public Acomodo? Acomodar(IReadOnlyList<ImagenPorAcomodar> imagenes) =>
        AcomodoDeImagenes.Acomodar(imagenes, Hoja, Modo, Valor, Separacion, Girar, HojaCompleta, Modo == ModoDelTamano.AltoYAncho ? Ancho : null);
}
