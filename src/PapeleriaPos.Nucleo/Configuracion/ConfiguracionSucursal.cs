using PapeleriaPos.Nucleo.Telegram;

namespace PapeleriaPos.Nucleo.Configuracion;

/// <summary>Ajustes de operación de una sucursal que configura el dueño.</summary>
public class ConfiguracionSucursal : IVersionado
{
    /// <summary>Los tickets en espera que se ven como ficha en la venta mientras no se cambie (antes era fijo).</summary>
    public const int FichasEnEsperaPorOmision = 3;

    /// <summary>Lo más que se ven como ficha: los demás van en «Más».</summary>
    public const int FichasEnEsperaMaximo = 6;

    public const int LargoNombreTienda = 60;
    public const int LargoDireccion = 120;
    public const int LargoTelefono = 30;

    public Guid SucursalId { get; set; }

    /// <summary>Al llegar a este efectivo en una caja, se pide hacer un retiro. Vacío: sin límite.</summary>
    public long? LimiteEfectivoCentavos { get; set; }

    // ── La tienda (la Configuración nueva, entrega 7) ──

    /// <summary>El nombre de la tienda: sale en la entrada de las cajas. Vacío: el de la sucursal.</summary>
    public string? NombreTienda { get; set; }

    public string? Direccion { get; set; }

    public string? Telefono { get; set; }

    /// <summary>Cuántos tickets en espera se ven como ficha junto a «Poner en espera»; los demás van en «Más».</summary>
    public int FichasEnEspera { get; set; } = FichasEnEsperaPorOmision;

    /// <summary>Lo que propone «Abrir turno» como fondo: Enter con el campo vacío lo toma. Vacío: se escribe cada vez.</summary>
    public long? FondoSugeridoCentavos { get; set; }

    // ── Alertas por Telegram (entrega 4) ──

    /// <summary>Las alertas que el dueño apagó, separadas por coma.</summary>
    public string AlertasApagadas { get; set; } = "";

    /// <summary>Faltante o sobrante en un corte a partir del cual se avisa.</summary>
    public long UmbralCorteCentavos { get; set; } = 5000;

    public long UmbralDevolucionCentavos { get; set; } = 20000;
    public long UmbralSalidaCentavos { get; set; } = 50000;

    /// <summary>Un ajuste o una merma con este costo o más avisa al dueño.</summary>
    public long UmbralAjusteCentavos { get; set; } = 20000;
    public int MinutosSinConexion { get; set; } = 10;

    /// <summary>Horario de la tienda: un turno abierto fuera de él avisa.</summary>
    public TimeOnly HoraApertura { get; set; } = new(8, 0);

    public TimeOnly HoraCierre { get; set; } = new(21, 0);

    // ── Compras (fase 2, entrega 2) ──

    /// <summary>
    /// Debajo de este margen (centésimas: 3000 = 30 %), una compra avisa y sugiere precio. Cada departamento puede tener
    /// el suyo.
    /// </summary>
    public int MargenMinimoCentesimas { get; set; } = Catalogo.Margen.MinimoInicial;

    // ── Etiquetas (fase 2, entrega 4) ──

    /// <summary>La hoja de etiquetas que se compra: una de <see cref="Catalogo.FormatoEtiquetas.Comunes"/> o la propia.</summary>
    public string EtiquetasFormato { get; set; } = Catalogo.FormatoEtiquetas.PorOmision.Id;

    /// <summary>Las medidas de una hoja que no es de las comunes.</summary>
    public Catalogo.FormatoEtiquetas? EtiquetasPropio { get; set; }

    /// <summary>Cuánto mover todo para que caiga en las etiquetas (décimas de milímetro): + a la derecha, + hacia abajo.</summary>
    public int EtiquetasAjusteXDecimas { get; set; }

    public int EtiquetasAjusteYDecimas { get; set; }

    // ── Sugerido de compra (fase 2, entrega 4) ──

    /// <summary>Cada cuánto se compra: lo que tiene que alcanzar un pedido.</summary>
    public int SugeridoCoberturaDias { get; set; } = Inventario.SugeridoCompra.Parametros.PorOmision.CoberturaDias;

    /// <summary>Lo que se guarda de más por si el proveedor tarda o se vende más: el mínimo.</summary>
    public int SugeridoColchonDias { get; set; } = Inventario.SugeridoCompra.Parametros.PorOmision.ColchonDias;

    /// <summary>
    /// «Administrar mínimos» (dueño, 2026-11-16): prendido, el sugerido cubre por producto cada cuánto se surte (no la cobertura
    /// general) y «Bajos en inventario» usa los mínimos que calcula para lo que no tiene mínimo propio. Por omisión, apagado.
    /// </summary>
    public bool AdministrarMinimos { get; set; }

    /// <summary>
    /// «Mandar los conteos a eleventa» (dueño, 2026-11-27; docs/propuestas/conteo-del-celular-a-eleventa.md, entrega 3): solo en el
    /// piloto con eleventa. Prendido, y con el puente escribiendo, aceptar un conteo del celular le manda a eleventa cada diferencia
    /// como un ajuste de inventario. Apagado (como llega), aceptar deja la lista «por capturar» a mano y no se le escribe nada.
    /// </summary>
    public bool MandarConteosAEleventa { get; set; }

    /// <summary>
    /// <b>Ya no se lee</b> desde el PR 3 de terminar el puente: lo reemplazó el «Interruptor con eleventa», en la memoria del servicio. El primer
    /// arranque la deja en falso (una en verdadero sería una trampa al volver a la versión anterior) y se quita con la entrega 6.2 del central
    /// (respuesta 3 de la revisora, 2026-12-11). Antes:
    /// «Quién manda en el catálogo» (docs/propuestas/central-catalogo-unico.md, decisión 2): solo cuenta en el piloto con eleventa, con
    /// su lectura prendida (<c>Eleventa:Activo</c>). Apagado (como llega), manda eleventa: el nombre, los códigos de la pieza, el precio
    /// de menudeo, el costo, si se vende y la baja de un producto de eleventa se hacen allá y la lectura los trae; aquí tienen candado.
    /// Prendido, manda el POS: esos candados se sueltan. Los del inventario no: siguen con <c>Eleventa:Activo</c> (decisión 5). Es de
    /// la sucursal y vive en la base, aparte de la configuración de la PC, para que viaje con el central.
    /// </summary>
    public bool ElPosMandaEnElCatalogo { get; set; }

    /// <summary>
    /// <b>Ya no se lee</b> desde el PR 3 de terminar el puente, como <see cref="ElPosMandaEnElCatalogo"/>: se queda en falso y se quita con la
    /// entrega 6.2 del central. Antes:
    /// «Recibir mercancía en el POS» (dueño, 2026-11-30; docs/propuestas/recibir-mercancia-con-eleventa.md, R2): solo en el piloto con eleventa,
    /// con su lectura prendida. Prendido, y con el puente escribiendo, las tres formas de recibir (agregar inventario, a ciegas y con factura) se
    /// abren aquí, la existencia sube al recibir y la bandeja le escribe a eleventa lo mismo que su F4. Apagado (como llega), recibir sigue
    /// cerrado con la lectura prendida (el candado del inventario). Los ajustes, las mermas y los conteos siguen cerrados.
    /// </summary>
    public bool RecibirEnElPos { get; set; }

    /// <summary>
    /// «Rastreo de copias» (docs/propuestas/cuenta-de-copias.md, paso 1; el dueño, 2026-12-01): la bitácora de lo que contaron las impresoras
    /// contra lo que se cobró, en Reportes › Impresiones por período y en el corte. Apagado al llegar: cada sucursal lo enciende (se empieza
    /// por la matriz; una sucursal que solo lee y cobra en eleventa no tiene con qué comparar hasta que el POS cobre ahí, docs/impresion.md).
    /// Solo muestra: no toca el inventario ni los costos.
    /// </summary>
    public bool RastreoDeCopias { get; set; }

    /// <summary>
    /// Los productos (variantes) que son copias en esta sucursal: sus ventas cuentan como copias cobradas, por cantidad (piezas). Los pone el
    /// dueño (el de Alt+1, por ejemplo); ninguno viene de fábrica ni de otra sucursal. Vacío: solo cuentan las copias registradas en F2.
    /// </summary>
    public List<Guid>? ProductosDeCopias { get; set; }

    // ── Venta (rediseño, entrega 0) ──

    /// <summary>
    /// «Modo compacto de las variantes» (dueño, 2026-12-04; docs/propuestas/variantes-compactas.md): en la búsqueda de la venta, → entra a las
    /// fichitas del renglón de una familia y ← → eligen entre ellas, sin desplegar un renglón por variante. Apagado (como llega), como siempre.
    /// Es de toda la tienda: la misma tecla hace lo mismo en todas las cajas.
    /// </summary>
    public bool VariantesCompactas { get; set; }

    /// <summary>
    /// Los rápidos: botones de la venta para lo que no tiene código de barras y se vende todo el día (Alt+1 a Alt+6).
    /// Vacío: sin rápidos.
    /// </summary>
    public List<Rapido>? Rapidos { get; set; }

    /// <summary>La hoja que se usa, con sus medidas.</summary>
    public Catalogo.FormatoEtiquetas FormatoDeEtiquetas() =>
        EtiquetasFormato == Catalogo.FormatoEtiquetas.Propio && EtiquetasPropio is { } propio
            ? propio
            : Catalogo.FormatoEtiquetas.Comunes.FirstOrDefault(f => f.Id == EtiquetasFormato) ?? Catalogo.FormatoEtiquetas.PorOmision;

    public long Version { get; set; }
    public DateTime ModificadoUtc { get; set; }

    public bool Avisa(TipoAlerta tipo) => !Apagadas().Contains(tipo);

    public IReadOnlyList<TipoAlerta> Apagadas() =>
        AlertasApagadas.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => Enum.TryParse<TipoAlerta>(a, out var t) ? (TipoAlerta?)t : null)
            .OfType<TipoAlerta>()
            .ToList();

    public void Apagar(IEnumerable<TipoAlerta> tipos) => AlertasApagadas = string.Join(",", tipos.Distinct().Order());

    /// <summary>Fuera del horario de la tienda (hora de México).</summary>
    public bool FueraDeHorario(DateTime local)
    {
        var hora = TimeOnly.FromDateTime(local);
        return hora < HoraApertura || hora > HoraCierre;
    }
}
