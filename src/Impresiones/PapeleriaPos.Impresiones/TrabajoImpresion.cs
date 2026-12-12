using System.Text.Json;
using System.Text.Json.Nodes;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones;

public enum EstadoTrabajo
{
    Impreso,
    /// <summary>La impresora lo detuvo (atasco, cancelación en el panel): las hojas reales se verifican con el contador.</summary>
    TerminoConError,
}

public enum EstadoCobroImpresion
{
    PorCobrar,
    Cobrada,
    /// <summary>Se imprimió y no se cobró (con motivo): su costo es pérdida.</summary>
    NoVendida,

    /// <summary>
    /// La copia de un trámite («T-0042 · CURP», <see cref="TrabajoDeTramite"/>; 2026-10-31): va incluida en él y se cobra con su
    /// producto en el ticket, así que no sale en F2 ni lleva precio; se queda su costo. Las copias de más de un trámite, no: esas se
    /// cobran en F2 como cualquier impresión.
    /// </summary>
    EnTramite,
}

public enum TipoTrabajoImpresion
{
    /// <summary>Salió desde una PC: lo midió el agente de esa caja.</summary>
    Impresion,

    /// <summary>Copias hechas en el panel de la impresora: se registran a mano al cobrarlas.</summary>
    Copia,

    /// <summary>
    /// Caras que contó la impresora y nadie registró (2026-11-08): copias del panel o lo que se imprimió desde un celular. La tarjeta
    /// «Copias o celular» la pone sola el servicio (<see cref="ConciliacionDelContador"/>), con el precio estimado; va en la línea
    /// «Impresiones». Sus <see cref="TrabajoImpresion.CarasContadas"/> son las que se le cuentan al contador; sus <see cref="TrabajoImpresion.Caras"/>,
    /// las que se cobran.
    /// </summary>
    Contador,
}

/// <summary>Lo que se dice al cambiar el precio de una impresión (2026-11-29): igual en el servicio y en F2.</summary>
public static class TextosDelPrecio
{
    public const string ContadorSinPrecio = "Una tarjeta «Copias o celular» cambia mientras la impresora cuenta: pártela antes de cambiarle el precio.";

    /// <summary>Con autorización, el motivo es obligatorio (el dueño, 2026-11-29); para quien puede, nunca.</summary>
    public const string FaltaElMotivo = "Escribe el motivo del cambio de precio.";
}

public enum MotivoNoVendida
{
    NoEraLoQueQueria,
    SalioMal,
    Atasco,
    Otro,
}

/// <summary>
/// Un trabajo que salió de una impresora de la sucursal desde una de sus PC: lo midió el agente de esa caja y el servicio le puso
/// costo y precio con los costos de esa impresora (el modelo de Control Print; <see cref="CostosDeImpresora"/>).
/// </summary>
public class TrabajoImpresion
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>
    /// La impresora de donde salió (2026-11-03); en las copias, la del panel donde se hicieron. Vacío solo en lo de antes de varias
    /// impresoras que no se pudo ligar: cuenta como de la primera de la sucursal.
    /// </summary>
    public Guid? ImpresoraId { get; set; }

    public TipoTrabajoImpresion Tipo { get; set; }

    /// <summary>La caja de la PC desde la que se imprimió (en las copias, la que las registró).</summary>
    public Guid CajaId { get; set; }

    /// <summary>Quien atendía en esa caja al imprimir (vacío si nadie había entrado).</summary>
    public Guid? AtendioId { get; set; }

    public required string Pc { get; set; }
    public required string Cola { get; set; }
    public long SpoolId { get; set; }
    public required string Documento { get; set; }

    /// <summary>
    /// «Impresión N» en el central (paso 3b): el consecutivo del día de su <see cref="ImpresoUtc"/> (hora de México) en la sucursal.
    /// Se fija al registrarla y ya no cambia; una que llega tarde toma el que sigue. El nombre del documento no sube.
    /// </summary>
    public int? NumeroDelDia { get; set; }

    /// <summary>
    /// El día (hora de México) del contador que dio <see cref="NumeroDelDia"/>: se guarda con él para que el central no lo vuelva a
    /// calcular de la hora (revisión del PR #286). Vacío mientras no tiene número.
    /// </summary>
    public DateOnly? DiaDelNumero { get; set; }

    /// <summary>
    /// Cómo se nombra una impresión en un texto que se guarda (la bitácora, una autorización): «Impresión N», nunca el nombre del
    /// documento, que no sube al central. Sin número todavía (escrita por fuera de EF, hasta que arranque el servicio), «una impresión».
    /// </summary>
    public static string NombreEnTexto(int? numeroDelDia) => numeroDelDia is { } n ? $"«Impresión {n}»" : "una impresión";

    /// <summary>
    /// Lo que se queda en lugar del nombre del documento de un cliente unos días después de cobrarlo o de dejarlo como no vendido (auditoría 2,
    /// A6-15), como la miniatura. Si el nombre parecía un servicio (<see cref="ServiciosReconocidos.De"/>), el de <see cref="NombreDeServicio"/>.
    /// </summary>
    public const string NombreQuitado = "(nombre quitado)";

    /// <summary>
    /// El nombre que se queda por cada servicio reconocido: uno que <see cref="ServiciosReconocidos.De"/> reconoce como el mismo servicio, para
    /// que el reporte de las impresiones los siga contando después de quitar el nombre de verdad (que puede llevar la CURP del cliente).
    /// </summary>
    private static readonly Dictionary<string, string> NombresDeServicio = new(StringComparer.Ordinal)
    {
        [ServiciosReconocidos.Curp.Clave] = "CURP",
        [ServiciosReconocidos.ReciboCfe.Clave] = "Recibo CFE",
        [ServiciosReconocidos.ActaNacimiento.Clave] = "Acta de nacimiento",
        [ServiciosReconocidos.ConstanciaSat.Clave] = "Constancia de situación fiscal",
        [ServiciosReconocidos.VigenciaImss.Clave] = "Vigencia de derechos IMSS",
        [ServiciosReconocidos.Cita.Clave] = "Cita verificación",
    };

    /// <summary>El nombre que se queda para ese servicio (<see cref="NombresDeServicio"/>); <see cref="NombreQuitado"/> si no tiene uno.</summary>
    public static string NombreDeServicio(ServicioReconocido servicio) => NombresDeServicio.GetValueOrDefault(servicio.Clave, NombreQuitado);

    /// <summary>Todos los que puede dejar <see cref="NombreNeutro"/>: lo que ya tiene uno de estos no se vuelve a revisar.</summary>
    public static IReadOnlyList<string> NombresNeutros { get; } = [NombreQuitado, .. NombresDeServicio.Values.Distinct()];

    /// <summary>
    /// El nombre sin nada del cliente: el del servicio que parecía, o <see cref="NombreQuitado"/>. El de un trabajo del panel de los trámites
    /// («T-0042 · CURP») ya es del POS y se queda igual (así el reporte tampoco lo cuenta como servicio, que se cobró con su producto).
    /// </summary>
    /// <param name="caras">Las que salieron, si se saben: con más de <see cref="ServiciosReconocidos.MaximoCaras"/> no es servicio.</param>
    public static string NombreNeutro(string? documento, int? caras) =>
        TrabajoDeTramite.SeLlamaComoUnTramite(documento) ? documento!
        : ServiciosReconocidos.De(documento, caras) is { } servicio ? NombreDeServicio(servicio)
        : NombreQuitado;

    public string? UsuarioWindows { get; set; }
    public DateTime ImpresoUtc { get; set; }

    /// <summary>Cuando se mandó a la cola: desde ahí puede subir el contador de la impresora.</summary>
    public DateTime? EnviadoUtc { get; set; }

    public EstadoTrabajo Estado { get; set; }

    // Lo que se imprimió.
    public int Paginas { get; set; }
    public int Copias { get; set; }
    public int Caras { get; set; }
    public int CarasColor { get; set; }
    public int Hojas { get; set; }
    public bool Color { get; set; }
    public bool Duplex { get; set; }
    public required string Tamano { get; set; }
    public required string TipoPapel { get; set; }
    public required string Calidad { get; set; }

    /// <summary>Si la tinta se midió página por página (o se estimó por número de páginas).</summary>
    public bool Medido { get; set; }

    public string? Nota { get; set; }
    public byte[]? Miniatura { get; set; }

    /// <summary>Tinta que estimó el modelo por canal (pulgadas cuadradas a cobertura total): la base de la calibración.</summary>
    public double TintaC { get; set; }
    public double TintaM { get; set; }
    public double TintaY { get; set; }
    public double TintaK { get; set; }

    /// <summary>
    /// Caras que contó la impresora para este trabajo (vacío mientras no se verifica). Menos que <see cref="Caras"/>:
    /// un atasco o una cancelación en el panel, que Windows no ve.
    /// </summary>
    public int? CarasContadas { get; set; }

    public bool FaltaronCaras => CarasContadas is { } c && c < Caras;

    // Costo y precio (solo el dueño ve el costo).
    public long CostoTintaCentavos { get; set; }
    public long CostoPapelCentavos { get; set; }

    /// <summary>Caja de mantenimiento, luz, depreciación y extras.</summary>
    public long CostoOtrosCentavos { get; set; }

    public long CostoCentavos { get; set; }
    public decimal MargenPorcentaje { get; set; }
    public long PrecioCentavos { get; set; }

    /// <summary>
    /// El precio del trabajo completo cuando se cobra solo lo que salió (<see cref="CobrarSoloLoQueSalio"/>); en las
    /// copias, el precio sugerido si se cobró otro.
    /// </summary>
    public long? PrecioCompletoCentavos { get; set; }

    /// <summary>Cobertura por página y ajustes, para volver a calcular si cambian los costos.</summary>
    public required string DetalleJson { get; set; }

    // Cobro.
    public EstadoCobroImpresion Cobro { get; set; }
    public Guid? VentaId { get; set; }
    public DateTime? CobroUtc { get; set; }
    public MotivoNoVendida? MotivoNoVendida { get; set; }
    public string? NotaNoVendida { get; set; }
    public Guid? MarcoId { get; set; }

    // Lo cotizado (2026-11-08): si es la impresión de un PDF que se cotizó antes (<see cref="CotizacionImpresion"/>, <see cref="LoCotizado"/>).

    /// <summary>La cotización de la que es la impresión.</summary>
    public Guid? CotizacionId { get; set; }

    /// <summary>El precio que se cotizó.</summary>
    public long? PrecioCotizadoCentavos { get; set; }

    /// <summary>El precio que calculó la impresión (el de siempre), para cobrarlo en lugar de lo cotizado.</summary>
    public long? PrecioImpresoCentavos { get; set; }

    /// <summary>Se cobra lo cotizado (<see cref="PrecioCentavos"/> es lo cotizado); si no, lo impreso.</summary>
    public bool CobraLoCotizado { get; set; }

    // El precio cambiado a mano (2026-11-29, docs/propuestas/cambiar-precio-de-una-impresion.md): Ctrl+E en F2, con «Cambiar un precio en la
    // venta». <see cref="PrecioCentavos"/> es el nuevo; aquí queda el de antes, quién y cuándo.

    // El papel del inventario en que salió (2026-11-30, P en F2): <see cref="TipoPapel"/> sigue siendo el del driver, con el que se midió la
    // tinta; este es el papel que de verdad se usó, el que se cobra y el que baja del inventario al cobrar.

    /// <summary>El producto del inventario del papel que se usó (su variante, por hoja); vacío: el del papel de la Configuración.</summary>
    public Guid? PapelVarianteId { get; set; }

    /// <summary>El nombre de ese producto como se eligió.</summary>
    public string? PapelProducto { get; set; }

    /// <summary>
    /// Lo que pagaba el cliente por hoja de ese papel y lo que costaba la hoja al elegirlo: con ellos se vuelve a poner cuando una tarjeta del
    /// contador o de copias se rehace (crece, se encoge o se le restan copias; revisión del PR #258).
    /// </summary>
    public long? PapelPrecioHojaCentavos { get; set; }

    public long? PapelCostoHojaCentavos { get; set; }

    /// <summary>El papel del inventario que se eligió, con lo de entonces; vacío si es el de la Configuración.</summary>
    public PapelDelInventario? PapelElegido => PapelVarianteId is { } id && PapelPrecioHojaCentavos is { } precio
        ? new PapelDelInventario(id, PapelProducto ?? "", precio, PapelCostoHojaCentavos)
        : null;

    /// <summary>El precio que tenía antes del cambio (el calculado, el cotizado o el de solo lo que salió); vacío si no se cambió.</summary>
    public long? PrecioAntesDelCambioCentavos { get; set; }

    /// <summary>Quién lo cambió (el usuario de la sesión).</summary>
    public Guid? PrecioCambiadoPorId { get; set; }

    public DateTime? PrecioCambiadoUtc { get; set; }

    /// <summary>La nota del cambio: opcional para quien puede, el motivo para quien lo cambia con autorización.</summary>
    public string? NotaDelPrecio { get; set; }

    public bool PrecioCambiado => PrecioAntesDelCambioCentavos is not null;

    public const string ConPrecioCambiado = "Tiene el precio cambiado: vuelve al de antes (Ctrl+E) para cambiar lo que se cobra.";

    /// <summary>
    /// Se cobra <paramref name="precioCentavos"/> en lugar de lo que tenía. Cambiarlo otra vez guarda el de antes del primer cambio. Las
    /// tarjetas «Copias o celular» no (cambian mientras la impresora cuenta), ni lo que ya no está por cobrar. Que no quede debajo del costo lo
    /// revisa quien llama (<see cref="DebajoDelCosto"/>).
    /// </summary>
    public void CambiarPrecio(long precioCentavos, Guid usuarioId, DateTime ahoraUtc, string? nota)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (Tipo == TipoTrabajoImpresion.Contador)
            throw new InvalidOperationException(TextosDelPrecio.ContadorSinPrecio);
        // Con un servicio marcado, su precio es lo que se cobró por el servicio: se cambia ahí (S).
        if (ServicioId is not null)
            throw new InvalidOperationException(ConServicio);
        if (precioCentavos <= 0)
            throw new ArgumentException("El precio tiene que ser más de $0: para no cobrarla, márcala como no vendida.");
        PrecioAntesDelCambioCentavos ??= PrecioCentavos;
        (PrecioCentavos, PrecioCambiadoPorId, PrecioCambiadoUtc) = (precioCentavos, usuarioId, ahoraUtc);
        NotaDelPrecio = string.IsNullOrWhiteSpace(nota) ? null : nota.Trim()[..Math.Min(nota.Trim().Length, LargoNotaDelPrecio)];
    }

    /// <summary>Lo más que lleva la nota del precio.</summary>
    public const int LargoNotaDelPrecio = 80;

    /// <summary>Vuelve al precio que tenía antes del cambio.</summary>
    public void VolverAlPrecioDeAntes()
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (PrecioAntesDelCambioCentavos is not { } antes)
            return;
        (PrecioCentavos, PrecioAntesDelCambioCentavos, PrecioCambiadoPorId, PrecioCambiadoUtc, NotaDelPrecio) = (antes, null, null, null, null);
    }

    /// <summary>Si ese precio queda debajo de lo que cuesta imprimirla (el dueño, 2026-11-29: «se revisa y nunca se permite»).</summary>
    public bool DebajoDelCosto(long precioCentavos) => precioCentavos < CostoCentavos;

    /// <summary>
    /// El servicio en que se marcó (2026-11-28; docs/propuestas/servicios-en-las-impresiones.md): una CURP, un recibo, «otro servicio». Solo
    /// para medir: se cobra en la línea «Impresiones» como siempre, con lo que se cobró por el servicio en <see cref="PrecioCentavos"/>.
    /// </summary>
    public Guid? ServicioId { get; set; }

    /// <summary>El precio de la impresión antes de marcarla como servicio: vuelve si se quita el servicio.</summary>
    public long? PrecioSinServicioCentavos { get; set; }

    /// <summary>El precio de la impresión, sin el servicio (lo que se cobraría solo por imprimirla).</summary>
    public long PrecioDeLaImpresionCentavos => PrecioSinServicioCentavos ?? PrecioCentavos;

    public const string ConServicio = "Tiene un servicio marcado: quítalo antes (S en F2).";

    /// <summary>Se marca como (parte de) un servicio: se cobra <paramref name="precioCentavos"/>, su parte de lo que se cobró.</summary>
    public void MarcarServicio(Guid servicioId, long precioCentavos)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (Tipo == TipoTrabajoImpresion.Contador)
            throw new InvalidOperationException("Una tarjeta «Copias o celular» cambia mientras la impresora cuenta: pártela antes de marcarla como servicio.");
        // Con el precio cambiado a mano (2026-11-29), lo que costaba imprimirla es el de antes del cambio; el cambio se deja.
        if (ServicioId is null)
            PrecioSinServicioCentavos = PrecioAntesDelCambioCentavos ?? PrecioCentavos;
        (PrecioAntesDelCambioCentavos, PrecioCambiadoPorId, PrecioCambiadoUtc, NotaDelPrecio) = (null, null, null, null);
        (ServicioId, PrecioCentavos) = (servicioId, precioCentavos);
    }

    /// <summary>Deja de ser servicio: vuelve el precio de la impresión.</summary>
    public void QuitarServicio()
    {
        if (ServicioId is null)
            return;
        (PrecioCentavos, ServicioId, PrecioSinServicioCentavos) = (PrecioDeLaImpresionCentavos, null, null);
    }

    /// <summary>
    /// Es la impresión de una cotización: se guarda lo cotizado y lo impreso, y se cobra lo cotizado si <paramref name="cobrarLoCotizado"/>
    /// (salió igual y su precio está cerca: <see cref="LoCotizado.SeCobraSinPreguntar"/>).
    /// </summary>
    public void LigarCotizacion(CotizacionImpresion cotizacion, bool cobrarLoCotizado)
    {
        (CotizacionId, PrecioCotizadoCentavos, PrecioImpresoCentavos) = (cotizacion.Id, cotizacion.PrecioCentavos, PrecioCentavos);
        ElegirLoCotizado(cobrarLoCotizado);
    }

    /// <summary>El cajero elige qué se cobra: lo cotizado o lo que calculó la impresión.</summary>
    public void CobrarLoCotizado(bool loCotizado)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (CotizacionId is null)
            throw new InvalidOperationException($"«{Documento}» no se cotizó.");
        if (ServicioId is not null)
            throw new InvalidOperationException(ConServicio);
        if (PrecioCompletoCentavos is not null)
            throw new InvalidOperationException("Ya se cobra solo lo que salió.");
        if (PrecioCambiado)
            throw new InvalidOperationException(ConPrecioCambiado);
        ElegirLoCotizado(loCotizado);
    }

    private void ElegirLoCotizado(bool loCotizado)
    {
        CobraLoCotizado = loCotizado;
        PrecioCentavos = loCotizado ? PrecioCotizadoCentavos!.Value : PrecioImpresoCentavos!.Value;
    }

    public void Cobrar(Guid ventaId, DateTime ahoraUtc)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        (Cobro, VentaId, CobroUtc) = (EstadoCobroImpresion.Cobrada, ventaId, ahoraUtc);
    }

    /// <summary>
    /// Lo que contó la impresora. Si salieron menos caras, el costo (tinta, papel y lo demás) baja en proporción: es lo
    /// que de verdad se gastó. El precio se queda como el del trabajo completo hasta que se decida cobrar solo lo que salió.
    /// </summary>
    public void AplicarCarasContadas(int contadas)
    {
        contadas = Math.Clamp(contadas, 0, Math.Max(0, Caras));
        CarasContadas = contadas;
        if (Caras <= 0 || contadas >= Caras)
            return;
        GuardarSinVerificar();
        var f = (double)contadas / Caras;
        (TintaC, TintaM, TintaY, TintaK) = (TintaC * f, TintaM * f, TintaY * f, TintaK * f);
        long Escalar(long centavos) => (long)Math.Round(centavos * f, MidpointRounding.AwayFromZero);
        (CostoTintaCentavos, CostoPapelCentavos, CostoOtrosCentavos) = (Escalar(CostoTintaCentavos), Escalar(CostoPapelCentavos), Escalar(CostoOtrosCentavos));
        CostoCentavos = CostoTintaCentavos + CostoPapelCentavos + CostoOtrosCentavos;
        CarasColor = Math.Min(CarasColor, contadas);
    }

    /// <summary>La propiedad de <see cref="DetalleJson"/> con lo de antes de escalar (<see cref="GuardarSinVerificar"/>).</summary>
    public const string SinVerificar = "SinVerificar";

    /// <summary>
    /// Antes de escalar por las caras contadas (2026-12-09, aprobado por la revisora): la tinta, los tres costos y las caras a color como se
    /// midieron, en <see cref="DetalleJson"/> bajo «SinVerificar». Hoy nada los lee; quedan para que una cuenta que llegue tarde (una foto lenta
    /// en la L5590) pueda volver a poner el costo. Se agrega al objeto que ya está, sin tocar lo demás («Ajustes», «Paginas», «Margen»). Si el
    /// detalle no es un objeto JSON, o ya lo tiene, no se hace nada y el escalado sigue como siempre: nunca truena.
    /// </summary>
    private void GuardarSinVerificar()
    {
        try
        {
            if (JsonNode.Parse(DetalleJson) is not JsonObject detalle || detalle.ContainsKey(SinVerificar))
                return;
            detalle[SinVerificar] = new JsonObject
            {
                ["TintaC"] = TintaC, ["TintaM"] = TintaM, ["TintaY"] = TintaY, ["TintaK"] = TintaK,
                ["CostoTintaCentavos"] = CostoTintaCentavos, ["CostoPapelCentavos"] = CostoPapelCentavos, ["CostoOtrosCentavos"] = CostoOtrosCentavos,
                ["CarasColor"] = CarasColor,
            };
            DetalleJson = detalle.ToJsonString(ComoSeEscribe);
        }
        catch (Exception)
        {
            // Lo guardado es un extra: sin él, el trabajo se escala como siempre.
        }
    }

    private static readonly JsonSerializerOptions ComoSeEscribe = new() { WriteIndented = true };

    /// <summary>
    /// Caras que la impresora contó tarde (A3, 2026-12-09; <see cref="Medicion.CortosPendientes"/>): suben <see cref="CarasContadas"/>, hasta
    /// <see cref="Caras"/>. Mientras está por cobrar (o en un trámite), el costo y la tinta vuelven a lo que salió, desde lo guardado en «SinVerificar» (si no
    /// está, se quedan). Ya cobrado, solo cambia la cuenta: el costo se queda como se cobró, igual que en la venta. Resuelto por una persona
    /// («No vendida» o «Cobrar lo que salió») no cambia nada. El precio nunca. Devuelve cuántas caras se le acreditaron.
    /// </summary>
    public int AcreditarCarasTardias(int caras)
    {
        if (caras <= 0 || CarasContadas is not { } antes || antes >= Caras || Resuelto)
            return 0;
        var ahora = Math.Min(Caras, antes + caras);
        CarasContadas = ahora;
        // Por cobrar, o en un trámite (su costo no se copia a una venta: el reporte lo lee del trabajo), el costo vuelve; cobrada, se queda
        // como se cobró (revisión del #401).
        if (Cobro is EstadoCobroImpresion.PorCobrar or EstadoCobroImpresion.EnTramite && LoDeAntes() is { } o)
        {
            var f = (double)ahora / Caras;
            (TintaC, TintaM, TintaY, TintaK) = (o.TintaC * f, o.TintaM * f, o.TintaY * f, o.TintaK * f);
            long Escalar(long centavos) => (long)Math.Round(centavos * f, MidpointRounding.AwayFromZero);
            (CostoTintaCentavos, CostoPapelCentavos, CostoOtrosCentavos) =
                (Escalar(o.CostoTintaCentavos), Escalar(o.CostoPapelCentavos), Escalar(o.CostoOtrosCentavos));
            CostoCentavos = CostoTintaCentavos + CostoPapelCentavos + CostoOtrosCentavos;
            CarasColor = Math.Min(o.CarasColor, ahora);
        }
        return ahora - antes;
    }

    /// <summary>Una persona ya lo resolvió como «no salió»: «No vendida», o «Cobrar lo que salió».</summary>
    public bool Resuelto => Cobro == EstadoCobroImpresion.NoVendida || PrecioCompletoCentavos is not null;

    private sealed record ComoSeMidio(double TintaC, double TintaM, double TintaY, double TintaK, long CostoTintaCentavos, long CostoPapelCentavos,
        long CostoOtrosCentavos, int CarasColor);

    /// <summary>Lo que guardó <see cref="GuardarSinVerificar"/>; vacío si no está o no se puede leer.</summary>
    private ComoSeMidio? LoDeAntes()
    {
        try
        {
            return JsonNode.Parse(DetalleJson) is JsonObject detalle && detalle[SinVerificar] is JsonObject guardado
                ? guardado.Deserialize<ComoSeMidio>()
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Lo que dice «Revisar hojas» en F2 cuando la impresora contó menos caras. No da por hecho un atasco: una impresión lenta (una foto en la
    /// L5590) puede salir después de que se cerró la cuenta (2026-12-09, propuesta aprobada por la revisora). Quien cobra ve la hoja.
    /// </summary>
    public static string RevisarHojas(int contadas, int caras) => contadas == 0
        ? $"La impresora contó 0 de {caras} caras. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida."
        : $"La impresora contó {contadas} de {caras} caras. Si salió completa, cóbrala como siempre; si faltaron caras, cobra lo que salió.";

    /// <summary>Por qué «solo lo que salió» no se puede con cero caras contadas.</summary>
    public const string NoContoNinguna =
        "La impresora no contó ninguna cara. Si salió completa, cóbrala como siempre; si no salió nada, márcala como no vendida.";

    /// <summary>Con un atasco o una cancelación, se cobran solo las caras que salieron (el precio lo calcula quien llama).</summary>
    public void CobrarSoloLoQueSalio(long precioCentavos)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (!FaltaronCaras || CarasContadas == 0)
            throw new InvalidOperationException(CarasContadas == 0
                ? NoContoNinguna
                : "La impresora contó todas las caras de este trabajo.");
        if (PrecioCompletoCentavos is not null)
            throw new InvalidOperationException("Ya se cobra solo lo que salió.");
        if (ServicioId is not null)
            throw new InvalidOperationException(ConServicio);
        if (PrecioCambiado)
            throw new InvalidOperationException(ConPrecioCambiado);
        (PrecioCompletoCentavos, PrecioCentavos) = (PrecioCentavos, Math.Min(precioCentavos, PrecioCentavos));
    }

    /// <summary>Si se cancela o se devuelve la venta, vuelve a estar por cobrar.</summary>
    public void Liberar() => (Cobro, VentaId, CobroUtc) = (EstadoCobroImpresion.PorCobrar, null, null);

    public void MarcarNoVendida(MotivoNoVendida motivo, string? nota, Guid usuarioId, DateTime ahoraUtc)
    {
        if (Cobro != EstadoCobroImpresion.PorCobrar)
            throw new InvalidOperationException($"«{Documento}» ya no está por cobrar.");
        if (ServicioId is not null)
            throw new InvalidOperationException(ConServicio);
        if (motivo == Impresiones.MotivoNoVendida.Otro && string.IsNullOrWhiteSpace(nota))
            throw new ArgumentException("Con «otro», escribe qué pasó.");
        (Cobro, MotivoNoVendida, NotaNoVendida, MarcoId, CobroUtc) = (EstadoCobroImpresion.NoVendida, motivo, nota?.Trim(), usuarioId, ahoraUtc);
    }
}

/// <summary>
/// Los costos y márgenes de impresión de una sucursal (la configuración de Control Print, guardada tal cual en JSON). Cómo se lee cada
/// impresora (su dirección, el aviso de tinta y cada cuánto) es de cada una desde el 2026-11-03 (<see cref="Impresora"/>): antes vivía
/// aquí, y la migración «VariasImpresoras» lo pasó a la impresora 1.
/// </summary>
public class ConfiguracionImpresion
{
    public Guid SucursalId { get; set; }
    public required string CostosJson { get; set; }
    public DateTime ModificadoUtc { get; set; }
}

/// <summary>
/// Unos costos de la sucursal que se reemplazaron (2026-10-29): cada vez que cambian (los de Control Print, o en Configuración), los de
/// antes se quedan aquí, con sus fechas. Así nada se pierde, ni la calibración de la tinta, que va en los costos (un Control Print
/// reinstalado traería los de fábrica). Desde el 2026-11-03 también lo propio de una impresora (<see cref="ImpresoraId"/>).
/// </summary>
public class HistorialCostosImpresion
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>
    /// Vacío: los costos de la sucursal (<see cref="CostosJson"/> es un <c>CostSettings</c>). Con una impresora: lo propio de ella que se
    /// reemplazó (<see cref="CostosJson"/> es un <see cref="CostosDeImpresora"/>; vacío si no tenía nada propio).
    /// </summary>
    public Guid? ImpresoraId { get; set; }

    /// <summary>Desde cuándo eran los de la sucursal.</summary>
    public DateTime DesdeUtc { get; set; }

    /// <summary>Cuándo se reemplazaron.</summary>
    public DateTime HastaUtc { get; set; }

    /// <summary>De dónde vinieron los que los reemplazaron («Control Print», «Configuración»); vacío si no se sabe.</summary>
    public string? PorLosDe { get; set; }

    public required string CostosJson { get; set; }
}

/// <summary>
/// Una lectura de la impresora por la red (SNMP y su página de estado): niveles en porcentaje restante y contadores.
/// Con ellas se verifican las hojas que salieron, se compara el contador con lo cobrado y se calibra la tinta.
/// </summary>
public class LecturaImpresora
{
    public Guid Id { get; set; } = Ids.Nuevo();
    public Guid SucursalId { get; set; }

    /// <summary>De qué impresora (2026-11-03). Vacío solo en las de antes que no se pudieron ligar: cuentan como de la primera.</summary>
    public Guid? ImpresoraId { get; set; }

    public DateTime TomadaUtc { get; set; }
    public int? TintaK { get; set; }
    public int? TintaC { get; set; }
    public int? TintaM { get; set; }
    public int? TintaY { get; set; }

    /// <summary>Vida restante de la caja de mantenimiento.</summary>
    public int? Mantenimiento { get; set; }

    /// <summary>Caras que lleva la impresora en total (todas las fuentes: PC, copias, celular).</summary>
    public long? Contador { get; set; }

    public long? ContadorColor { get; set; }
    public long? ContadorBN { get; set; }
    public string? Serie { get; set; }

    /// <summary>De <see cref="Contador"/>, las caras copiadas desde el panel (2026-11-28; vacío si la impresora no lo dice).</summary>
    public long? ContadorCopias { get; set; }

    /// <summary>De las copias, a color.</summary>
    public long? ContadorCopiasColor { get; set; }

    /// <summary>Las hojas de cada entrada de papel, como texto: «1:10 2:300 3:5000» (2026-11-28; vacío si no lo dice).</summary>
    public string? Hojas { get; set; }

    public static string? HojasComoTexto(IReadOnlyDictionary<int, long>? hojas) =>
        hojas is { Count: > 0 } ? string.Join(' ', hojas.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value}")) : null;

    public static Dictionary<int, long> HojasDe(string? texto)
    {
        var hojas = new Dictionary<int, long>();
        foreach (var par in (texto ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = par.Split(':');
            if (partes.Length == 2 && int.TryParse(partes[0], out var entrada) && long.TryParse(partes[1], out var n))
                hojas[entrada] = n;
        }
        return hojas;
    }
}

/// <summary>
/// Un papel del inventario para una impresión (2026-11-30, P en F2): su variante (por hoja), su nombre, lo que paga el cliente por hoja (su
/// precio de menudeo) y lo que cuesta la hoja (su último costo; vacío si no se sabe).
/// </summary>
public sealed record PapelDelInventario(Guid VarianteId, string Nombre, long PrecioHojaCentavos, long? CostoHojaCentavos);
