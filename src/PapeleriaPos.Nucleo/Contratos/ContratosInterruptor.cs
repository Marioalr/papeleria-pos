using System.Globalization;
using PapeleriaPos.Nucleo.Control;

namespace PapeleriaPos.Nucleo.Contratos;

// ── El «Interruptor con eleventa» (terminar el puente, docs/propuestas/puente-terminacion.md, sección 6; PR 3) ──
// Uno por sucursal, en la memoria del servicio de la caja principal: reemplaza a «El POS manda en el catálogo» y a «Recibir mercancía en
// el POS». Se prende arriba de sus pantallas (Alt+E), lee eleventa antes de prenderse y se apaga solo. Solo sirve para convivir con
// eleventa: se quita al dejarlo.

/// <summary>Cómo está el interruptor.</summary>
public enum EstadoDelInterruptor
{
    /// <summary>Eleventa manda: lo de las pantallas del interruptor se hace allá.</summary>
    Apagado,

    /// <summary>El POS manda: lo que se guarde en sus pantallas baja a eleventa, y en eleventa no se modifica nada.</summary>
    Prendido,

    /// <summary>
    /// Ya se apagó, pero falta que llegue a eleventa algo de lo que se guardó con él prendido (N2): no se edita, y la lectura no pisa.
    /// </summary>
    TerminandoDeMandar,
}

/// <summary>
/// Las seis pantallas donde se prende y donde cuenta quién está (sección 6).
/// </summary>
public enum PantallaDelInterruptor
{
    /// <summary>Productos (F3): cuenta la página, con o sin la ficha abierta.</summary>
    Productos,
    AgregarInventario,
    RecibirMercancia,
    ComprasYNotas,
    RecibirConFactura,
    AbrirPaquete,
}

/// <summary>Por qué se apagó.</summary>
public enum MotivoDeApagado
{
    /// <summary>15 minutos sin guardar nada.</summary>
    SinGuardar,

    /// <summary>5 minutos sin que ninguna caja esté en sus pantallas.</summary>
    SinNadie,

    /// <summary>Alguien lo apagó: «Apagar ahora» en Configuración, o Alt+E desde la franja.</summary>
    AMano,

    /// <summary>Se reinició el servicio: el interruptor vive en su memoria.</summary>
    Reinicio,
}

/// <summary>Cómo está el interruptor, para la franja de cada pantalla, las tarjetas de Inventario y el renglón de Configuración.</summary>
/// <param name="EnElPiloto">Si la tienda convive con eleventa (su lectura prendida): sin eso no hay interruptor ni franja.</param>
/// <param name="NoSePrende">Por qué esta caja principal no lo puede prender (sin el puente escribiendo, sin la opción de la PC); vacío si puede.</param>
/// <param name="DesdeLocal">Prendido: desde cuándo.</param>
/// <param name="PorQuien">Prendido: quién lo prendió.</param>
/// <param name="SeApagaLocal">Prendido: a qué hora se apaga solo, la misma que aplica el servicio (respuesta 5 de la revisora).</param>
/// <param name="SinLeer">Prendido sin la lectura de eleventa, que no contestó (M7).</param>
/// <param name="Faltan">Terminando de mandar: cuántos cambios faltan por llegar, solo de lo que lo sostiene (N2).</param>
/// <param name="Tardan">Terminando de mandar: por qué tardan («eleventa no contesta desde las 16:31»); vacío si no se sabe.</param>
/// <param name="Apagado">Cuándo y por qué se apagó la última vez; vacío si no se ha prendido desde que arrancó el servicio.</param>
/// <param name="EnUso">Dónde se está usando: qué caja está en cuál de sus pantallas.</param>
public sealed record InterruptorDto(
    bool EnElPiloto, EstadoDelInterruptor Estado, string? NoSePrende, DateTime? DesdeLocal, string? PorQuien, DateTime? SeApagaLocal,
    bool SinLeer, int Faltan, string? Tardan, ApagadoDto? Apagado, IReadOnlyList<UsoDelInterruptorDto> EnUso)
{
    /// <summary>Fuera del piloto: no hay interruptor.</summary>
    public static InterruptorDto FueraDelPiloto { get; } = new(false, EstadoDelInterruptor.Apagado, null, null, null, null, false, 0, null, null, []);
}

/// <param name="Local">A qué hora se apagó.</param>
/// <param name="Quien">Quien lo apagó a mano (<see cref="MotivoDeApagado.AMano"/>).</param>
public sealed record ApagadoDto(DateTime Local, MotivoDeApagado Motivo, string? Quien = null);

/// <summary>Una caja que está en una de las pantallas del interruptor.</summary>
public sealed record UsoDelInterruptorDto(Guid CajaId, string Caja, PantallaDelInterruptor Pantalla);

/// <summary>
/// Prender el interruptor desde una de sus pantallas, con el permiso de esa pantalla (respuesta 4 del dueño). Antes lee eleventa; si se
/// cancela la petición mientras lee (Esc), no se prende.
/// </summary>
/// <param name="OtraVez">«Prenderlo otra vez» tras apagarse a media captura: la pantalla no repitió el aviso (quien capturaba ya lo vio).</param>
public sealed record SolicitudPrenderInterruptor(Guid UsuarioId, PantallaDelInterruptor Pantalla, bool OtraVez = false);

/// <summary>«Apagar ahora» (Configuración) o Alt+E desde la franja.</summary>
/// <param name="AunqueSeUse">Ya se confirmó que otra caja está capturando en una de sus pantallas.</param>
public sealed record SolicitudApagarInterruptor(Guid UsuarioId, bool AunqueSeUse = false);

/// <summary>El latido de una pantalla del interruptor (cada 30 segundos mientras está abierta), o su salida al cerrarla o dejarla.</summary>
public sealed record LatidoDelInterruptor(PantallaDelInterruptor Pantalla, bool Salir = false);

/// <summary>Los textos del interruptor, los mismos en la caja y en el servicio (las maquetas aprobadas por el dueño, 2026-12-04).</summary>
public static class TextosDelInterruptor
{
    public const string Nombre = "Interruptor con eleventa";

    /// <summary>El código con que el servicio dice que no guardó porque el interruptor ya no está prendido (sección 6, M8).</summary>
    public const string CodigoApagado = "interruptor-apagado";

    /// <summary>El código con que «Apagar ahora» pide confirmar porque otra caja está capturando en una de sus pantallas.</summary>
    public const string CodigoEnUso = "interruptor-en-uso";

    /// <summary>El aviso al prenderlo, el de la sección 6 tal cual, renglón por renglón.</summary>
    public static IReadOnlyList<string> Aviso { get; } =
    [
        "No modifiques nada en eleventa mientras esté prendido: puede causar problemas.",
        "En eleventa sí puedes: vender, cancelar y devolver, entradas y salidas de efectivo, y el corte.",
        "No: productos, precios, departamentos, recibir mercancía (F4), ajustes de inventario ni eliminar.",
        "Se apaga solo 5 minutos después de salir de esta pantalla, o tras 15 minutos sin guardar nada.",
    ];

    public const string Leyendo = "Leyendo eleventa… Se prende en cuanto termine de leerla. Sin leerla, no se prende.";

    /// <summary>Lo que dice la barra de abajo de cada una de sus pantallas.</summary>
    public const string Tecla = "prender o apagar el interruptor";

    /// <summary>El nombre de cada pantalla, como lo dice la caja.</summary>
    public static string NombreDe(PantallaDelInterruptor pantalla) => pantalla switch
    {
        PantallaDelInterruptor.Productos => "Productos",
        PantallaDelInterruptor.AgregarInventario => "Agregar inventario",
        PantallaDelInterruptor.RecibirMercancia => "Recibir mercancía",
        PantallaDelInterruptor.ComprasYNotas => "Compras y notas",
        PantallaDelInterruptor.RecibirConFactura => "Recibir con factura",
        PantallaDelInterruptor.AbrirPaquete => "Abrir un paquete",
        _ => pantalla.ToString(),
    };

    /// <summary>
    /// El permiso de cada pantalla: con él se prende ahí (respuesta 4 del dueño, «el de la pantalla»; M9). En «Compras y notas», «Costear
    /// compra», que es con el que se cierra la compra.
    /// </summary>
    public static AccionControlada PermisoDe(PantallaDelInterruptor pantalla) => pantalla switch
    {
        PantallaDelInterruptor.Productos => AccionControlada.EditarCatalogo,
        PantallaDelInterruptor.AgregarInventario => AccionControlada.AgregarInventario,
        PantallaDelInterruptor.RecibirMercancia => AccionControlada.RecibirMercancia,
        PantallaDelInterruptor.ComprasYNotas => AccionControlada.CostearCompra,
        PantallaDelInterruptor.RecibirConFactura => AccionControlada.RecibirConFactura,
        PantallaDelInterruptor.AbrirPaquete => AccionControlada.AbrirPaquete,
        _ => throw new ArgumentOutOfRangeException(nameof(pantalla)),
    };

    /// <summary>«16:35»: las horas de 0 a 24, como en el resto de la caja.</summary>
    public static string Hora(DateTime local) => local.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>«faltan 2 cambios por llegar» / «falta 1 cambio por llegar».</summary>
    public static string FaltanCambios(int faltan) => faltan == 1 ? "falta 1 cambio por llegar" : $"faltan {faltan} cambios por llegar";

    /// <summary>Por qué se apagó: «15 minutos sin guardar».</summary>
    public static string Motivo(ApagadoDto a) => a.Motivo switch
    {
        MotivoDeApagado.SinGuardar => "15 minutos sin guardar",
        MotivoDeApagado.SinNadie => "5 minutos sin nadie en sus pantallas",
        MotivoDeApagado.AMano => a.Quien is { } quien ? $"lo apagó {quien}" : "lo apagaron",
        MotivoDeApagado.Reinicio => "se reinició el servicio",
        _ => a.Motivo.ToString(),
    };

    /// <summary>«Se apagó solo a las 16:35 (15 minutos sin guardar).» / «Lo apagó Ana a las 16:35.»</summary>
    public static string SeApago(ApagadoDto a) => a.Motivo switch
    {
        MotivoDeApagado.AMano => $"Lo apagó {a.Quien ?? "alguien"} a las {Hora(a.Local)}.",
        MotivoDeApagado.Reinicio => $"Se apagó a las {Hora(a.Local)}: se reinició el servicio.",
        _ => $"Se apagó solo a las {Hora(a.Local)} ({Motivo(a)}).",
    };

    /// <summary>
    /// Lo que dice el servicio cuando no guardó porque el interruptor ya no está prendido (sección 6, «Si se apaga a media captura»; maqueta
    /// 7a): «No se guardó: el interruptor se apagó solo a las 16:35, mientras capturabas (15 minutos sin guardar). Lo que tecleaste sigue aquí.»
    /// </summary>
    public static string NoSeGuardo(ApagadoDto? a, EstadoDelInterruptor estado)
    {
        var porque = a switch
        {
            null => "el interruptor con eleventa está apagado",
            { Motivo: MotivoDeApagado.AMano } => $"{a.Quien ?? "alguien"} apagó el interruptor a las {Hora(a.Local)}, mientras capturabas",
            { Motivo: MotivoDeApagado.Reinicio } => $"el interruptor se apagó a las {Hora(a.Local)}, mientras capturabas (se reinició el servicio)",
            _ => $"el interruptor se apagó solo a las {Hora(a.Local)}, mientras capturabas ({Motivo(a)})",
        };
        var terminando = estado == EstadoDelInterruptor.TerminandoDeMandar ? "; está terminando de mandar lo que se guardó con él prendido" : "";
        return $"No se guardó: {porque}{terminando}. Lo que tecleaste sigue aquí.";
    }

    /// <summary>
    /// La franja con el interruptor prendido o terminando de mandar (maquetas 1d, 1e y 1f), igual en todas sus pantallas. Apagado, cada
    /// pantalla dice lo suyo.
    /// </summary>
    public static string? Franja(InterruptorDto i) => i.Estado switch
    {
        EstadoDelInterruptor.Prendido when i.SinLeer =>
            "Prendido, pero eleventa no contesta: se prendió sin leerla. Lo que guardes espera en la bandeja y llega cuando eleventa vuelva. "
            + $"No modifiques nada en eleventa. {DesdeYQuien(i)}; se apaga solo a las {HoraDeApagado(i)}.",
        EstadoDelInterruptor.Prendido =>
            $"Prendido: no modifiques nada en eleventa. {DesdeYQuien(i)}. Se apaga solo a las {HoraDeApagado(i)} si no se guarda nada; cada guardado lo recorre.",
        EstadoDelInterruptor.TerminandoDeMandar =>
            $"Terminando de mandar: {FaltanCambios(i.Faltan)} a eleventa.{Tardan(i)} Mientras, aquí no se captura.",
        _ => null,
    };

    /// <summary>La etiqueta de su tarjeta en Inventario (maquetas 6a y 6b).</summary>
    public static string Etiqueta(InterruptorDto i) => i.Estado switch
    {
        EstadoDelInterruptor.Prendido => $"interruptor prendido hasta las {HoraDeApagado(i)}",
        EstadoDelInterruptor.TerminandoDeMandar => $"terminando de mandar: faltan {i.Faltan}",
        _ => "interruptor apagado",
    };

    /// <summary>
    /// Lo que dice el renglón de Configuración › Inventario después de «Aquí solo se ve cómo está.» (maquetas 9a y 9c).
    /// </summary>
    public static string Ahora(InterruptorDto i)
    {
        var uso = i.EnUso.Count == 0 ? ""
            : " Lo está usando " + string.Join(", ", i.EnUso.Select(u => $"{u.Caja}, en «{NombreDe(u.Pantalla)}»")) + ".";
        return i.Estado switch
        {
            EstadoDelInterruptor.Prendido =>
                $"Ahora: prendido desde las {Hora(i.DesdeLocal ?? default)}{(i.PorQuien is { } quien ? $", por {quien}" : "")}; se apaga solo a las {HoraDeApagado(i)}."
                + (i.SinLeer ? " Se prendió sin leer eleventa, que no contesta." : "") + uso,
            EstadoDelInterruptor.TerminandoDeMandar =>
                $"Ahora: terminando de mandar; {FaltanCambios(i.Faltan)} a eleventa.{Tardan(i)}" + (i.Apagado is { } a ? $" {SeApago(a)}" : ""),
            _ => "Ahora: apagado." + (i.Apagado is { } apagado ? $" {SeApago(apagado)}" : ""),
        };
    }

    /// <summary>El «!» de Ventas mientras está prendido o terminando de mandar (maquetas 8a y 8b): su título.</summary>
    public const string TituloDelAviso = "No modifiques nada en eleventa: solo vender";

    /// <summary>El «!» de Ventas: su texto. Vacío si está apagado (no hay «!»).</summary>
    public static string? TextoDelAviso(InterruptorDto i) => i.Estado switch
    {
        EstadoDelInterruptor.Prendido when i.SinLeer =>
            $"Se prendió sin leer eleventa, que no contesta: lo que se guarde espera en la bandeja. Se apaga solo a las {HoraDeApagado(i)}.",
        EstadoDelInterruptor.Prendido => $"Se apaga solo a las {HoraDeApagado(i)}.",
        EstadoDelInterruptor.TerminandoDeMandar => $"Terminando de mandar: {FaltanCambios(i.Faltan)}.{Tardan(i)}",
        _ => null,
    };

    private static string DesdeYQuien(InterruptorDto i) =>
        $"Desde las {Hora(i.DesdeLocal ?? default)}" + (i.PorQuien is { } quien ? $", por {quien}" : "");

    private static string HoraDeApagado(InterruptorDto i) => i.SeApagaLocal is { } hora ? Hora(hora) : "--:--";

    private static string Tardan(InterruptorDto i) => i.Tardan is { Length: > 0 } porque ? $" Tardan porque {porque}." : "";
}
