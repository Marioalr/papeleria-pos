using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// <c>central.db</c>: lo propio del central (docs/propuestas/central-subida-y-cuadre.md, «Los archivos del central»), con su contexto y
/// sus migraciones (<c>Central/Migraciones</c>), aparte del <see cref="PosDbContext"/> de las tiendas: las sucursales enlazadas con la
/// huella de su llave (y si esperan a que se actualice el central), los códigos de enlace, las épocas apartadas y los avisos para el dueño. Las filas de cada sucursal no van aquí: van en su
/// réplica (<see cref="ReplicasDelCentral"/>).
/// <para>
/// Para una migración nueva: <c>dotnet ef migrations add Nombre --project src/PapeleriaPos.Datos --context CentralDbContext
/// --output-dir Central/Migraciones</c>.
/// </para>
/// </summary>
public class CentralDbContext(DbContextOptions<CentralDbContext> options) : DbContext(options)
{
    /// <summary>El archivo, dentro de la carpeta de datos del central.</summary>
    public const string Archivo = "central.db";

    public DbSet<SucursalEnlazada> Sucursales => Set<SucursalEnlazada>();
    public DbSet<CodigoDeEnlace> Codigos => Set<CodigoDeEnlace>();
    public DbSet<EpocaApartada> EpocasApartadas => Set<EpocaApartada>();
    public DbSet<AvisoDelCentral> Avisos => Set<AvisoDelCentral>();

    /// <summary>
    /// Las opciones para <c>central.db</c> en <paramref name="carpeta"/>. Sin pool: cada operación abre y cierra, y la carpeta se puede
    /// borrar o mover sin conexiones guardadas.
    /// </summary>
    public static DbContextOptions<CentralDbContext> Opciones(string carpeta) =>
        new DbContextOptionsBuilder<CentralDbContext>().UseSqlite($"Data Source={Path.Combine(carpeta, Archivo)};Pooling=False").Options;

    /// <summary>Crea o migra <c>central.db</c> y la deja en WAL. Va al arrancar el central y antes de generar un código.</summary>
    public static async Task PrepararAsync(string carpeta, CancellationToken ct = default)
    {
        await using var db = new CentralDbContext(Opciones(carpeta));
        await db.Database.MigrateAsync(ct);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.AddInterceptors(AjustesAlAbrir.Instancia);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SucursalEnlazada>(e =>
        {
            e.ToTable("Sucursales");
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Nombre).IsRequired();
            e.Property(s => s.HuellaDeLlave).IsRequired();
            e.HasIndex(s => s.HuellaDeLlave).IsUnique();
        });
        modelBuilder.Entity<CodigoDeEnlace>(e =>
        {
            e.ToTable("Codigos");
            e.HasKey(c => c.Id);
            e.Property(c => c.Huella).IsRequired();
            e.HasIndex(c => c.Huella).IsUnique();
        });
        modelBuilder.Entity<EpocaApartada>(e =>
        {
            e.ToTable("EpocasApartadas");
            e.HasKey(a => a.Epoca);
            e.Property(a => a.Epoca).ValueGeneratedNever();
            e.HasIndex(a => a.SucursalId);
        });
        modelBuilder.Entity<AvisoDelCentral>(e =>
        {
            e.ToTable("Avisos");
            e.HasKey(a => a.Id);
            e.Property(a => a.Texto).IsRequired();
            e.HasIndex(a => a.FechaUtc);
        });
    }
}

/// <summary>Una sucursal enlazada: de su llave, solo la huella.</summary>
public class SucursalEnlazada
{
    /// <summary>La sucursal (la de su base, <c>EstaInstalacion.SucursalId</c>).</summary>
    public Guid Id { get; set; }

    /// <summary>Como se llama, para reconocerla.</summary>
    public required string Nombre { get; set; }

    /// <summary>La huella de su llave (SHA-256 en hexadecimal): la llave no se guarda.</summary>
    public required string HuellaDeLlave { get; set; }

    public DateTime EnlazadaUtc { get; set; }

    /// <summary>La época de su réplica vigente; nula hasta su primer lote.</summary>
    public Guid? Epoca { get; set; }

    /// <summary>Cuándo llegó su último lote, el que sea.</summary>
    public DateTime? UltimoLoteUtc { get; set; }

    /// <summary>
    /// Desde cuándo espera a que se actualice el central (cuarentena): mandó algo que este central no conoce. Se quita cuando le acepta
    /// un lote. No se guarda el lote: la tienda no borra sus marcas y lo vuelve a mandar.
    /// </summary>
    public DateTime? EsperaDesdeUtc { get; set; }

    /// <summary>Por qué espera (la estructura, el protocolo o las tablas que el central no conoce).</summary>
    public string? EsperaMotivo { get; set; }

    /// <summary>
    /// Cuántas filas se han quitado de su réplica por chocar en un valor único con una que llegó (un código de barras que pasó de un
    /// producto a otro). Cada una queda en el registro; si un duplicado de verdad se perdiera, el cuadre lo encuentra y esto lo dice.
    /// </summary>
    public long FilasQuitadasPorChoque { get; set; }
}

/// <summary>Un código de un solo uso para enlazar una sucursal: de él, solo la huella.</summary>
public class CodigoDeEnlace
{
    public int Id { get; set; }

    /// <summary>La huella del código ya normalizado (SHA-256 en hexadecimal).</summary>
    public required string Huella { get; set; }

    public DateTime CreadoUtc { get; set; }

    public DateTime VenceUtc { get; set; }

    /// <summary>Cuándo se usó: ya no sirve.</summary>
    public DateTime? UsadoUtc { get; set; }

    /// <summary>La sucursal que el código vuelve a enlazar (con llave nueva); nula para una sucursal que no está enlazada.</summary>
    public Guid? Reenlaza { get; set; }

    /// <summary>Los intentos con un código que no servía mientras este estaba vigente.</summary>
    public int Fallidos { get; set; }

    /// <summary>Anulado por intentos: ya no sirve.</summary>
    public bool Anulado { get; set; }
}

/// <summary>Una época de una sucursal que ya no es la vigente: su réplica se apartó, y un lote de ella se rechaza.</summary>
public class EpocaApartada
{
    public Guid Epoca { get; set; }

    public Guid SucursalId { get; set; }

    public DateTime ApartadaUtc { get; set; }

    /// <summary>Dónde quedó su réplica, relativo a la carpeta de datos (nula si no llegó a tener).</summary>
    public string? Carpeta { get; set; }
}

/// <summary>
/// Un aviso para el dueño (una sucursal que empezó una época nueva, muchas réplicas apartadas, poco disco). Se ve con
/// <c>central-avisos</c> en la máquina del central y, desde la 6.3, en el panel. Sin secretos ni datos de las filas.
/// </summary>
public class AvisoDelCentral
{
    public int Id { get; set; }

    /// <summary>La sucursal de la que habla, si es de una.</summary>
    public Guid? SucursalId { get; set; }

    public DateTime FechaUtc { get; set; }

    public required string Texto { get; set; }
}

/// <summary>Para <c>dotnet ef migrations add … --context CentralDbContext</c>: no se conecta a ninguna base real.</summary>
internal sealed class CentralDbContextFactory : IDesignTimeDbContextFactory<CentralDbContext>
{
    public CentralDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CentralDbContext>().UseSqlite("Data Source=diseno-central.db").Options);
}
