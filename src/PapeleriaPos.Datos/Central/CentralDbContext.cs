using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// <c>central.db</c>: lo propio del central (docs/propuestas/central-subida-y-cuadre.md, «Los archivos del central»), con su contexto y
/// sus migraciones (<c>Central/Migraciones</c>), aparte del <see cref="PosDbContext"/> de las tiendas: las sucursales enlazadas con la
/// huella de su llave, los códigos de enlace, las épocas apartadas y la cuarentena. Las filas de cada sucursal no van aquí: van en su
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
    public DbSet<LoteEnCuarentena> Cuarentena => Set<LoteEnCuarentena>();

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
        modelBuilder.Entity<LoteEnCuarentena>(e =>
        {
            e.ToTable("Cuarentena");
            e.HasKey(l => l.Id);
            e.Property(l => l.Estructura).IsRequired();
            e.Property(l => l.Motivo).IsRequired();
            e.Property(l => l.Archivo).IsRequired();
            e.Property(l => l.Huella).IsRequired();
            e.HasIndex(l => new { l.SucursalId, l.Huella }).IsUnique();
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

/// <summary>Un lote que el central todavía no puede aplicar: se guardó tal cual y espera a que se actualice.</summary>
public class LoteEnCuarentena
{
    public int Id { get; set; }

    public Guid SucursalId { get; set; }

    public Guid Epoca { get; set; }

    public int Protocolo { get; set; }

    public required string Estructura { get; set; }

    public long Desde { get; set; }

    public long Hasta { get; set; }

    /// <summary>Por qué no se aplicó.</summary>
    public required string Motivo { get; set; }

    /// <summary>El archivo con el cuerpo tal como llegó (gzip), relativo a la carpeta de datos.</summary>
    public required string Archivo { get; set; }

    /// <summary>La huella del cuerpo (SHA-256): el mismo lote dos veces se guarda una.</summary>
    public required string Huella { get; set; }

    public DateTime RecibidoUtc { get; set; }

    /// <summary>Cuándo se resolvió al arrancar el central actualizado; nula mientras espera.</summary>
    public DateTime? ResueltoUtc { get; set; }

    /// <summary>Cómo se resolvió (aceptado, repetido o rechazado, con su motivo).</summary>
    public string? Resultado { get; set; }
}

/// <summary>Para <c>dotnet ef migrations add … --context CentralDbContext</c>: no se conecta a ninguna base real.</summary>
internal sealed class CentralDbContextFactory : IDesignTimeDbContextFactory<CentralDbContext>
{
    public CentralDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CentralDbContext>().UseSqlite("Data Source=diseno-central.db").Options);
}
