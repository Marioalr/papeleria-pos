using PapeleriaPos.Nucleo.Catalogo;

namespace PapeleriaPos.Nucleo.Contratos;

// La lista contada con el celular, mandada a una caja (docs/celular-como-caja.md, «Mandar un conteo a una caja»; dueño, 2026-11-22).
// El celular solo dice qué y cuánto hay; la existencia la cambia la caja, cuando quien puede acepta la lista.

// ── Lo que usa el celular ────────────────────────────────────────────────────────────────────────────────────

/// <summary>Una caja a la que se le puede mandar un conteo ahora, o por qué no.</summary>
/// <param name="Recibe">Tiene un turno abierto de alguien con «Conteo completo de un departamento» (también en el piloto con eleventa, desde 2026-11-27).</param>
/// <param name="Atiende">Quien tiene el turno abierto ahí (el que puede aceptarla, si recibe).</param>
/// <param name="Codigo">Por qué no recibe: <c>sin-turno</c> o <c>sin-permiso</c>; vacío si recibe.</param>
/// <param name="PorQue">Lo mismo, para enseñarlo tal cual.</param>
/// <param name="Pendientes">Las listas que ya esperan ahí a que las revisen.</param>
public sealed record CajaParaContarDto(
    Guid Id, string Nombre, string Serie, bool Recibe, string? Atiende, string? Codigo, string? PorQue, int Pendientes);

/// <param name="Id">Lo pone el celular, uno por lista: si la respuesta no llega y la manda otra vez, no se duplica.</param>
/// <param name="Destino">La caja a la que va.</param>
/// <param name="ContadoUtc">Cuándo se terminó de contar; sin él, cuando llega. Desde ahí cuenta lo que se vende antes de aceptarla.</param>
/// <param name="UsuarioId">Quien contó, si entró en el celular con su usuario (<c>POST /api/sesion</c>); si no, va vacío.</param>
/// <param name="Renglones">
/// Cada producto con lo que hay en total, por su variante y presentación de la copia o, sin ellas, por su código (como en «mandar»).
/// La caja de 12 contada como caja se convierte a piezas; varios renglones del mismo producto se suman.
/// Cada uno puede traer su <c>contadoUtc</c> (su último escaneo): lo vendido después se cuenta desde ahí.
/// </param>
/// <param name="EnviadoUtc">
/// La hora del celular al mandar ESTE intento (2026-11-27). Con ella se corrige el reloj del celular: lo que le falte o le sobre contra
/// la hora de la caja principal se le suma a <paramref name="ContadoUtc"/> y a la de cada renglón.
/// </param>
public sealed record SolicitudMandarConteo(Guid Id, Guid Destino, DateTime? ContadoUtc, Guid? UsuarioId, IReadOnlyList<RenglonMandado> Renglones,
    DateTime? EnviadoUtc = null);

/// <summary>Un producto de la lista, como quedó.</summary>
/// <param name="Contado">Lo que mandó el celular, en unidad base (piezas, metros, kilos).</param>
/// <param name="Aceptado">Lo que se aplicó (cambiado o no en la caja); vacío si se quitó, si se rechazó la lista o si todavía no se revisa.</param>
/// <param name="Aplicado">
/// Ya quedó en el inventario. En el piloto con eleventa: cuadró, o alguien dijo que ya capturó su diferencia allá; mientras espera, no.
/// </param>
/// <param name="Nota">Por qué no se aplicó, qué cambió o cómo va («Lo quitaron en la caja», «Ya se contó después…», «Por capturar en eleventa: −3.»).</param>
/// <param name="Eleventa">
/// Solo en el piloto con eleventa, cómo va su diferencia allá: <c>por-capturar</c> (se capturará a mano) o <c>capturado</c> (alguien
/// dijo que ya la capturó). Con «Mandar los conteos a eleventa»: <c>pendiente</c> (va en camino), <c>enviado</c> (ya quedó allá) y
/// <c>por-revisar</c> (eleventa no lo tomó; la nota dice por qué). Vacío fuera
/// del piloto y cuando no hay nada que llevar allá. Es para el icono o el color: el texto para la persona es la <paramref name="Nota"/>.
/// </param>
public sealed record RenglonDeConteoDto(Guid VarianteId, string Descripcion, decimal Contado, decimal? Aceptado, bool Aplicado, string? Nota,
    string? Eleventa = null);

/// <summary>Cómo va una lista: lo contesta al mandarla y al preguntar después.</summary>
/// <param name="Estado"><c>recibida</c>, <c>aceptada</c>, <c>aceptada-con-cambios</c> o <c>rechazada</c>.</param>
/// <param name="Resolvio">Quien la aceptó o la rechazó.</param>
/// <param name="Motivo">Por qué se rechazó, si lo escribieron.</param>
/// <param name="Productos">Cuántos productos trae.</param>
/// <param name="Aplicados">Cuántos entraron al inventario.</param>
public sealed record EstadoConteoDto(
    Guid Id, Guid Destino, string Caja, string Estado, DateTime ContadoUtc, DateTime RecibidoUtc, DateTime? ResueltoUtc, string? Resolvio,
    string? Motivo, int Productos, int Aplicados, IReadOnlyList<RenglonDeConteoDto> Renglones);

// ── Lo que usa la caja que la recibe ─────────────────────────────────────────────────────────────────────────

/// <summary>Una lista que espera en esta caja (para el aviso y la lista de Inventario › Conteos del celular).</summary>
/// <param name="De">El celular («Celular de Luis»).</param>
/// <param name="Conto">Quien contó, si se sabe.</param>
public sealed record ConteoRecibidoDto(Guid Id, string De, string? Conto, DateTime ContadoLocal, DateTime RecibidoLocal, int Productos);

/// <summary>Un producto de la lista por revisar, con lo que hay ahora.</summary>
/// <param name="Detalle">Cómo lo mandó el celular, si no fue solo en su unidad: «2 Caja 12 + 5 Pieza».</param>
/// <param name="Contado">Lo que contó el celular, en unidad base.</param>
/// <param name="Desde">Lo que se movió desde que se contó (lo vendido, −; lo que entró, +): al aplicarlo queda <c>Contado + Desde</c>.</param>
/// <param name="Hoy">Lo que dice el sistema ahora.</param>
/// <param name="Superado">
/// Si ya se contó después (otra lista más nueva, el conteo del día, un ajuste…) o, en el piloto, si no existe en eleventa: no se
/// aplica, y por qué.
/// </param>
/// <param name="Aviso">
/// En el piloto con eleventa, algo que conviene saber antes de aceptarlo y que no lo impide: tiene una diferencia por capturar de
/// otra lista contada antes, que esta reemplaza.
/// </param>
/// <param name="YaContado">
/// Si otra lista del celular, ya aceptada, lo contó en los <see cref="AvisoYaContado.Dias"/> días antes de que se contara en esta:
/// cuándo, con qué celular y lo que quedó al aceptarla, de la más reciente («Ya se contó el 22/12 a las 10:42 con Celular de Luis:
/// 12.»). Solo avisa: aceptar no cambia. Vacío si no, y en lo que no se aplica (<paramref name="Superado"/>). La pantalla le agrega
/// qué hace aceptar (2026-12-10).
/// </param>
public sealed record RenglonPorRevisarDto(
    Guid VarianteId, string Descripcion, string? Codigo, UnidadBase Unidad, string? Detalle, decimal Contado, decimal Desde, decimal Hoy, string? Superado,
    string? Aviso = null, string? YaContado = null);

/// <summary>
/// «Ya contado hace poco» (dueño, 2026-12-09: «Solo el aviso»): al abrir una lista del celular, la caja dice qué productos ya se
/// contaron en otra lista aceptada en los últimos días, para ver a tiempo si la nueva trae solo una parte. No cambia cómo se acepta.
/// </summary>
public static class AvisoYaContado
{
    /// <summary>Cuántos días atrás se busca, de 24 horas, contados desde la hora en que se contó cada producto (el borde cuenta).</summary>
    public const int Dias = 14;
}

/// <param name="Eleventa">
/// En el piloto con eleventa, lo que dice la pantalla arriba de la lista: aceptar no cambia existencias, deja las diferencias por
/// capturar allá. Vacío fuera del piloto. Con él, «Hoy» es lo que dice eleventa (más lo que esta caja vendió y allá no ha llegado).
/// </param>
/// <param name="SinLectura">En el piloto, si eleventa no contestó al abrirla: lo que se ve es de su última lectura. No se puede aceptar así.</param>
/// <param name="SeManda">
/// En el piloto, con «Mandar los conteos a eleventa» prendido y el puente escribiendo: al aceptar, cada diferencia se le manda a
/// eleventa como ajuste (y la existencia de aquí la toma ya). Si no, queda la lista por capturar a mano.
/// </param>
public sealed record ConteoPorRevisarDto(ConteoRecibidoDto Lista, IReadOnlyList<RenglonPorRevisarDto> Renglones, string? Eleventa = null,
    string? SinLectura = null, bool SeManda = false);

/// <summary>Lo que queda de un producto al aceptar: lo contado, o lo que se corrigió en la caja (en unidad base).</summary>
public sealed record RenglonAceptado(Guid VarianteId, long CantidadMilesimas);

/// <param name="Renglones">Los que se aplican; los que no vienen se quitaron en la caja (no se tocan).</param>
public sealed record SolicitudAceptarConteo(Guid UsuarioId, IReadOnlyList<RenglonAceptado> Renglones);

public sealed record SolicitudRechazarConteo(Guid UsuarioId, string? Motivo);

// ── En el piloto con eleventa: la lista por capturar (2026-11-27) ────────────────────────────────────────────

/// <summary>Un producto con diferencia de una lista aceptada en el piloto: lo que hay que capturar en eleventa › Inventario › Ajustes.</summary>
/// <param name="Contado">Lo que se aceptó (lo contado, o lo que se corrigió en la caja), en unidad base.</param>
/// <param name="Desde">Lo que se movió desde que se contó hasta que se aceptó (lo vendido, −).</param>
/// <param name="Habia">Lo que decía eleventa al aceptar (con lo que esta caja vendió y allá no había llegado).</param>
/// <param name="Diferencia">Lo que se captura, con signo: <c>Contado + Desde − Habia</c>.</param>
/// <param name="DebeQuedar">Como debe quedar en eleventa si no se ha movido desde que se aceptó: <c>Habia + Diferencia</c>.</param>
public sealed record RenglonPorCapturarDto(
    Guid VarianteId, string Descripcion, string? Codigo, UnidadBase Unidad, decimal Contado, decimal Desde, decimal Habia, decimal Diferencia,
    decimal DebeQuedar);

/// <summary>Una lista aceptada en esta caja en el piloto con eleventa, con las diferencias que nadie ha dicho que ya capturó allá.</summary>
/// <param name="De">El celular («Celular de Luis»).</param>
/// <param name="Acepto">Quien la aceptó.</param>
/// <param name="Cuadran">Los productos de la lista que cuadraron: no llevan renglón, no hay nada que capturar de ellos.</param>
public sealed record ConteoPorCapturarDto(
    Guid Id, string De, string? Conto, DateTime ContadoLocal, DateTime AceptadoLocal, string? Acepto, int Cuadran,
    IReadOnlyList<RenglonPorCapturarDto> Renglones);

/// <summary>«Ya lo capturé en eleventa»: quien lo dice (con «Conteo completo de un departamento»).</summary>
public sealed record SolicitudConteoCapturado(Guid UsuarioId);

// ── En el piloto con eleventa: el conteo mandado como ajuste (2026-11-27) ────────────────────────────────────

/// <summary>Un producto con diferencia de una lista aceptada con «Mandar los conteos a eleventa»: cómo va su ajuste allá.</summary>
/// <param name="Contado">Lo que se aceptó, en unidad base.</param>
/// <param name="Desde">Lo que se movió desde que se contó hasta que se aceptó.</param>
/// <param name="Habia">Lo que decía el sistema al aceptar (eleventa, con lo que esta caja vendió y allá no había llegado).</param>
/// <param name="Diferencia">Lo que se le manda a eleventa, con signo: <c>Contado + Desde − Habia</c>. Nunca el total.</param>
/// <param name="Eleventa"><c>pendiente</c> (va a eleventa), <c>enviado</c> (ya quedó) o <c>por-revisar</c> (eleventa no lo tomó).</param>
/// <param name="Nota">Lo mismo, para la persona: «Va a eleventa», «Ya quedó en eleventa (ajuste #412)», «Eleventa no lo tomó: …».</param>
/// <param name="Ajuste">El folio del ajuste en eleventa, si ya quedó.</param>
public sealed record RenglonEnEleventaDto(
    Guid VarianteId, string Descripcion, string? Codigo, UnidadBase Unidad, decimal Contado, decimal Desde, decimal Habia, decimal Diferencia,
    string Eleventa, string Nota, int? Ajuste);

/// <summary>Una lista aceptada en esta caja cuyas diferencias se mandaron a eleventa.</summary>
/// <param name="Cuadran">Los productos de la lista que cuadraron: no llevan renglón.</param>
public sealed record ConteoEnEleventaDto(
    Guid Id, string De, string? Conto, DateTime ContadoLocal, DateTime AceptadoLocal, string? Acepto, int Cuadran,
    IReadOnlyList<RenglonEnEleventaDto> Renglones);

/// <summary>«Mandar los conteos a eleventa» (Configuración › Inventario, 2026-11-27).</summary>
/// <param name="EnElPiloto">Esta tienda convive con eleventa (su lectura prendida): solo ahí se ve el interruptor.</param>
/// <param name="Mandar">El interruptor. Apagado de fábrica.</param>
/// <param name="PuenteEscribe">El puente le escribe a eleventa (<c>Eleventa:Escribir</c>): sin eso, aunque esté prendido no se manda nada.</param>
public sealed record MandarConteosDto(bool EnElPiloto, bool Mandar, bool PuenteEscribe);

/// <param name="UsuarioId">Quien entró a la caja, con «Configuración de la tienda».</param>
public sealed record SolicitudMandarConteos(Guid UsuarioId, bool Mandar);

/// <summary>«Recibir mercancía en el POS» (Configuración › Inventario; docs/propuestas/recibir-mercancia-con-eleventa.md, R2).</summary>
/// <param name="EnElPiloto">Esta tienda convive con eleventa (su lectura prendida): solo ahí se ve el interruptor.</param>
/// <param name="Recibir">El interruptor, de la sucursal de esta instalación. Apagado de fábrica.</param>
/// <param name="PuenteEscribe">El puente le escribe a eleventa (<c>Eleventa:Escribir</c>): sin eso, aunque esté prendido recibir sigue cerrado.</param>
/// <param name="SinSucursal">La instalación todavía no sabe su sucursal: no se puede prender (qué hacer).</param>
/// <param name="SinMandar">Las recepciones que siguen en la bandeja sin llegar a eleventa (al apagarlo, esperan ahí).</param>
public sealed record RecibirEnElPosDto(bool EnElPiloto, bool Recibir, bool PuenteEscribe, string? SinSucursal = null, int SinMandar = 0);

/// <param name="UsuarioId">Quien entró a la caja, con «Configuración de la tienda».</param>
public sealed record SolicitudRecibirEnElPos(Guid UsuarioId, bool Recibir);
