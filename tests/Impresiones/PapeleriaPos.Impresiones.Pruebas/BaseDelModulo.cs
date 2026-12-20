using PapeleriaPos.Nucleo.Avisos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using PapeleriaPos.Impresiones.Datos;
using PapeleriaPos.Nucleo;

namespace PapeleriaPos.Impresiones.Pruebas;

/// <summary>
/// SQLite en memoria con solo las tablas del módulo (su mapeo, <see cref="ModeloImpresiones"/>) y un POS falso
/// (<see cref="PosDePrueba"/>): si el módulo necesitara algo del POS fuera del puerto, aquí no funcionaría.
/// </summary>
public sealed class BaseDelModulo : IAsyncDisposable
{
    private readonly SqliteConnection _conexion = new("Data Source=:memory:");

    public PosDePrueba Pos { get; } = new();

    public static async Task<BaseDelModulo> CrearAsync()
    {
        var baseDelModulo = new BaseDelModulo();
        await baseDelModulo._conexion.OpenAsync();
        await using var db = baseDelModulo.Contexto();
        await db.Database.EnsureCreatedAsync();
        return baseDelModulo;
    }

    /// <summary>Un contexto nuevo sobre la misma base, como cada operación del servicio.</summary>
    public ContextoImpresiones Contexto() => new(new DbContextOptionsBuilder<ContextoImpresiones>().UseSqlite(_conexion).Options);

    /// <summary>Un contexto nuevo con esos interceptores (para poner algo de otra caja a media operación, <see cref="AntesDeEscribir"/>).</summary>
    public ContextoImpresiones Contexto(params IInterceptor[] interceptores) =>
        new(new DbContextOptionsBuilder<ContextoImpresiones>().UseSqlite(_conexion).AddInterceptors(interceptores).Options);

    public RegistroImpresiones Registro(DbContext db) => new(db, Pos);

    public ServicioImpresora Impresora(DbContext db) => new(db, Pos);

    public ImpresionesEnLaVenta EnLaVenta(DbContext db) => new(db, Pos);

    public async ValueTask DisposeAsync() => await _conexion.DisposeAsync();
}

/// <summary>Un contexto con solo las tablas del módulo. Guarda como el del POS: los enum como texto y las fechas en UTC.</summary>
public sealed class ContextoImpresiones(DbContextOptions<ContextoImpresiones> opciones) : DbContext(opciones)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<FechaUtc>();
        configurationBuilder.Properties<Enum>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ModeloImpresiones.Configurar(modelBuilder);
}

/// <summary>SQLite no guarda la zona: al leer, las fechas se marcan como UTC (como en el POS).</summary>
internal sealed class FechaUtc() : ValueConverter<DateTime, DateTime>(
    f => f.Kind == DateTimeKind.Local ? f.ToUniversalTime() : DateTime.SpecifyKind(f, DateTimeKind.Utc),
    f => DateTime.SpecifyKind(f, DateTimeKind.Utc));

/// <summary>
/// El POS de las pruebas del módulo: una hora fija, las cajas que la prueba registra (todas de la misma sucursal) y los
/// avisos que el módulo pide, para revisarlos. Como el del POS, un aviso con una clave que ya salió no se repite.
/// </summary>
public sealed class PosDePrueba : IPosParaImpresiones
{
    public static readonly Guid Sucursal = Guid.NewGuid();

    /// <summary>15 de octubre de 2026 a mediodía en la Ciudad de México.</summary>
    public RelojFijo Hora { get; } = new(new DateTimeOffset(2026, 10, 15, 18, 0, 0, TimeSpan.Zero));

    public List<(Guid SucursalId, AvisoImpresiones Tipo, string Texto, string? Clave)> Avisos { get; } = [];

    /// <summary>Si la tienda está cerrada (fuera de su horario).</summary>
    public bool Cerrada { get; set; }

    private readonly Dictionary<Guid, CajaDelPos> _cajas = [];

    public TimeProvider Reloj => Hora;

    public CajaDelPos NuevaCaja(string nombre)
    {
        var caja = new CajaDelPos(Guid.NewGuid(), Sucursal, nombre);
        _cajas[caja.Id] = caja;
        return caja;
    }

    public Task<CajaDelPos?> CajaAsync(Guid cajaId, CancellationToken ct = default) => Task.FromResult(_cajas.GetValueOrDefault(cajaId));

    /// <summary>La primera que la prueba registró (o una nueva, «CAJA1», si no registró ninguna).</summary>
    public Task<CajaDelPos?> CajaPrincipalAsync(Guid sucursalId, CancellationToken ct = default) =>
        Task.FromResult<CajaDelPos?>(_cajas.Values.FirstOrDefault(c => c.SucursalId == sucursalId) ?? NuevaCaja("CAJA1"));

    public bool Avisar(Guid sucursalId, AvisoImpresiones tipo, string texto, string? clave = null)
    {
        if (clave is not null && Avisos.Any(a => a.Clave == clave))
            return false;
        Avisos.Add((sucursalId, tipo, texto, clave));
        return true;
    }

    public bool FueraDeHorario(Guid sucursalId, DateTime utc) => Cerrada;

    /// <summary>Los avisos que el módulo tiene puestos en el «!» de la caja, por su clave (el registro de verdad vive en el POS).</summary>
    public Dictionary<string, (NivelAviso Nivel, string Titulo, string Texto, AccionDeAviso? Accion, DateTime Desde)> EnLaCaja { get; } = [];

    public Task PonerAvisoAsync(Guid sucursalId, string clave, NivelAviso nivel, string titulo, string texto, AccionDeAviso? accion = null,
        Guid? cajaId = null, CancellationToken ct = default)
    {
        var desde = EnLaCaja.TryGetValue(clave, out var antes) ? antes.Desde : Hora.GetUtcNow().UtcDateTime;
        EnLaCaja[clave] = (nivel, titulo, texto, accion, desde);
        return Task.CompletedTask;
    }

    public Task QuitarAvisosAsync(Guid sucursalId, string prefijo, IReadOnlyCollection<string>? excepto = null, CancellationToken ct = default)
    {
        foreach (var clave in EnLaCaja.Keys.Where(k => k.StartsWith(prefijo, StringComparison.Ordinal) && excepto?.Contains(k) != true).ToList())
            EnLaCaja.Remove(clave);
        return Task.CompletedTask;
    }

    /// <summary>Costo por hoja (en pesos) de cada variante ligada al inventario, para pruebas del módulo.</summary>
    public Dictionary<Guid, decimal> CostosPapel { get; } = [];

    public Task<IReadOnlyDictionary<Guid, decimal>> CostosPapelPorHojaAsync(Guid sucursalId, IReadOnlyCollection<Guid> variantes,
        CancellationToken ct = default)
    {
        IReadOnlyDictionary<Guid, decimal> resultado = variantes
            .Where(CostosPapel.ContainsKey)
            .Distinct()
            .ToDictionary(v => v, v => CostosPapel[v]);
        return Task.FromResult(resultado);
    }
}
