using PapeleriaPos.Nucleo.Avisos;

namespace PapeleriaPos.Impresiones;

/// <summary>
/// Lo que el módulo de impresiones necesita del POS, y nada más (el puerto): la hora, las cajas, el horario de la tienda
/// y a quién avisar. El módulo no conoce las tablas ni los servicios del POS: el POS lo implementa sobre su base
/// (PapeleriaPos.Datos, <c>PosParaImpresiones</c>) y las pruebas del módulo con uno falso. Si al módulo le hace falta algo
/// más del POS, se agrega aquí, con su porqué.
/// </summary>
public interface IPosParaImpresiones
{
    /// <summary>La hora del POS: las pruebas la fijan.</summary>
    TimeProvider Reloj { get; }

    /// <summary>La caja de la PC que imprimió (o en la que se registraron unas copias), con su sucursal; vacío si no existe.</summary>
    Task<CajaDelPos?> CajaAsync(Guid cajaId, CancellationToken ct = default);

    /// <summary>
    /// La caja principal de la sucursal (o la primera activa si ninguna lo es); vacío si no tiene. Las tarjetas «Copias o celular»
    /// (2026-11-08) no salieron de ninguna PC, pero cada trabajo es de una caja: van a nombre de esta.
    /// </summary>
    Task<CajaDelPos?> CajaPrincipalAsync(Guid sucursalId, CancellationToken ct = default);

    /// <summary>
    /// Avisa al dueño. Regresa falso si no se manda: la sucursal tiene apagado ese aviso, no hay a quién mandarlo, o ya se
    /// mandó uno con la misma <paramref name="clave"/> (así un aviso no sale dos veces). Cómo y por dónde le llega lo decide
    /// el POS. No guarda: el aviso queda pendiente en la misma unidad de trabajo que usa el módulo, y se guarda con lo
    /// siguiente que este guarde (junto con lo que lo causó).
    /// </summary>
    bool Avisar(Guid sucursalId, AvisoImpresiones tipo, string texto, string? clave = null);

    /// <summary>
    /// Pone (o cambia) un aviso del módulo en el «!» de arriba de las cajas (2026-11-28): lo ven las cajas de la sucursal, o solo
    /// <paramref name="cajaId"/>. Con la misma <paramref name="clave"/> es el mismo aviso (no se mueve su «desde»). Como <see cref="Avisar"/>, no
    /// guarda: se guarda con lo siguiente que guarde el módulo.
    /// </summary>
    Task PonerAvisoAsync(Guid sucursalId, string clave, NivelAviso nivel, string titulo, string texto, AccionDeAviso? accion = null,
        Guid? cajaId = null, CancellationToken ct = default);

    /// <summary>Quita los avisos del módulo cuya clave empieza con <paramref name="prefijo"/>, menos los de <paramref name="excepto"/>. No guarda.</summary>
    Task QuitarAvisosAsync(Guid sucursalId, string prefijo, IReadOnlyCollection<string>? excepto = null, CancellationToken ct = default);

    /// <summary>Si a esa hora (UTC) la tienda de la sucursal está cerrada: con la tienda cerrada no se avisa que la impresora no responde.</summary>
    bool FueraDeHorario(Guid sucursalId, DateTime utc);

    /// <summary>
    /// Lo que cuesta en el inventario de <paramref name="sucursalId"/> una hoja de cada variante ligada a un papel de la Configuración
    /// (en pesos por hoja: costo promedio o, sin existencia, último costo de compra; auditoría 2, A8-05).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, decimal>> CostosPapelPorHojaAsync(Guid sucursalId, IReadOnlyCollection<Guid> variantes, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, decimal>>(new Dictionary<Guid, decimal>());
}

/// <summary>Los avisos del módulo, por tipo: el POS decide si sale cada uno (la sucursal los apaga por separado) y por dónde.</summary>
public enum AvisoImpresiones
{
    /// <summary>Una tinta o la caja de mantenimiento en el umbral, un consumible nuevo, o la impresora que no responde.</summary>
    Impresora,

    /// <summary>La impresora contó menos caras de las que se mandaron: un atasco o una cancelación en su panel.</summary>
    HojasFaltantes,

    /// <summary>
    /// Un trabajo de Control Print que se cobró en la caja 2 se cobró también en la caja principal (allá seguía «por cobrar»: el POS
    /// nunca le escribe; 2026-10-29).
    /// </summary>
    CobradaDosVeces,
}

/// <summary>Lo que se puede hacer desde un aviso en la caja: la clave de la acción que entiende la caja, el texto del botón y sus datos.</summary>
public sealed record AccionDeAviso(string Accion, string Texto, string? Datos = null);

/// <summary>Una caja del POS, vista desde el módulo.</summary>
/// <param name="Nombre">En las copias registradas en esa caja va como su «PC».</param>
public sealed record CajaDelPos(Guid Id, Guid SucursalId, string Nombre);
