using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PapeleriaPos.Datos.Central;

/// <summary>
/// <c>central.db</c>: lo propio del central (docs/propuestas/central-subida-y-cuadre.md, «Los archivos del central»), con su contexto y
/// sus migraciones (<c>Central/Migraciones</c>), aparte del <see cref="PosDbContext"/> de las tiendas: las sucursales enlazadas con la
/// huella de su llave (y si esperan a que se actualice el central), los códigos de enlace, las épocas apartadas, los avisos para el dueño
/// y cómo salió cada cuadre (<see cref="CuadreDeSucursal"/>). Las filas de cada sucursal no van aquí: van en su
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
    public DbSet<FilaQuitadaPorChoque> FilasQuitadas => Set<FilaQuitadaPorChoque>();
    public DbSet<CuadreDeSucursal> Cuadres => Set<CuadreDeSucursal>();
    public DbSet<CuentaDelPanel> Cuentas => Set<CuentaDelPanel>();
    public DbSet<PermisoDelPanel> PermisosDelPanel => Set<PermisoDelPanel>();
    public DbSet<RastroDelPanel> RastroDelPanel => Set<RastroDelPanel>();
    public DbSet<SesionDelPanel> SesionesDelPanel => Set<SesionDelPanel>();

    /// <summary>
    /// Las opciones para <c>central.db</c> en <paramref name="carpeta"/>. Sin pool: cada operación abre y cierra, y la carpeta se puede
    /// borrar o mover sin conexiones guardadas.
    /// </summary>
    public static DbContextOptions<CentralDbContext> Opciones(string carpeta) =>
        new DbContextOptionsBuilder<CentralDbContext>().UseSqlite($"Data Source={Path.Combine(carpeta, Archivo)};Pooling=False").Options;

    /// <summary>Crea o migra <c>central.db</c> y la deja en WAL. Va al arrancar el central y antes de generar un código.</summary>
    public static async Task PrepararAsync(string carpeta, CancellationToken ct = default)
    {
        // Como la base de la tienda: el candado de una migración que se cortó se quita, y se migra solo si falta algo, sin cancelarse.
        var archivo = Path.Combine(carpeta, Archivo);
        if (File.Exists(archivo))
            BaseDeDatos.QuitarCandadoDeMigraciones($"Data Source={archivo};Pooling=False");
        ct.ThrowIfCancellationRequested();
        await using var db = new CentralDbContext(Opciones(carpeta));
        if ((await db.Database.GetPendingMigrationsAsync(CancellationToken.None)).Any())
            await db.Database.MigrateAsync(CancellationToken.None);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", CancellationToken.None);
        PermisosDelCentral.Base(Path.Combine(carpeta, Archivo));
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
            // Por sucursal: dos sucursales con la misma época (una copia de la base de otra) no se estorban.
            e.HasKey(a => new { a.SucursalId, a.Epoca });
        });
        modelBuilder.Entity<FilaQuitadaPorChoque>(e =>
        {
            e.ToTable("FilasQuitadas");
            e.HasKey(f => f.Id);
            e.Property(f => f.Tabla).IsRequired();
            e.Property(f => f.Llave).IsRequired();
            e.HasIndex(f => f.SucursalId);
        });
        modelBuilder.Entity<AvisoDelCentral>(e =>
        {
            e.ToTable("Avisos");
            e.HasKey(a => a.Id);
            e.Property(a => a.Texto).IsRequired();
            e.HasIndex(a => a.FechaUtc);
            e.HasIndex(a => new { a.SucursalId, a.Motivo, a.ResueltoUtc });
        });
        modelBuilder.Entity<CuadreDeSucursal>(e =>
        {
            e.ToTable("Cuadres");
            e.HasKey(c => c.Id);
            e.Property(c => c.Resultado).IsRequired();
            e.Property(c => c.Distintas).IsRequired();
            e.Property(c => c.SinComparar).IsRequired();
            e.Property(c => c.SiguenDistintas).IsRequired();
            // Los de una sucursal, del más nuevo al más viejo (el Id va con el orden en que llegaron); y por fecha, para quitar los viejos.
            e.HasIndex(c => c.SucursalId);
            e.HasIndex(c => c.FechaUtc);
        });
        modelBuilder.Entity<CuentaDelPanel>(e =>
        {
            e.ToTable("Cuentas");
            e.HasKey(c => c.Id);
            e.Property(c => c.Nombre).IsRequired();
            e.HasIndex(c => c.Nombre).IsUnique();
        });
        modelBuilder.Entity<PermisoDelPanel>(e =>
        {
            e.ToTable("PermisosDelPanel");
            e.HasKey(p => new { p.CuentaId, p.SucursalId });
            e.HasOne<CuentaDelPanel>().WithMany().HasForeignKey(p => p.CuentaId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RastroDelPanel>(e =>
        {
            e.ToTable("RastroDelPanel");
            e.HasKey(r => r.Id);
            e.Property(r => r.Cuenta).IsRequired();
            e.Property(r => r.Direccion).IsRequired();
            e.HasIndex(r => r.FechaUtc);
            e.HasIndex(r => r.CuentaId);
        });
        modelBuilder.Entity<SesionDelPanel>(e =>
        {
            e.ToTable("SesionesDelPanel");
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Direccion).IsRequired();
            e.HasIndex(s => s.CuentaId);
            e.HasIndex(s => s.VenceAbsolutoUtc);
            e.HasOne<CuentaDelPanel>().WithMany().HasForeignKey(s => s.CuentaId).OnDelete(DeleteBehavior.Cascade);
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

    /// <summary>La cabecera del lote que espera: su época, su tramo y su estructura (el cuerpo no se guarda).</summary>
    public string? EsperaLote { get; set; }

    /// <summary>La huella (SHA-256) del cuerpo del lote que espera: para saber si la tienda manda el mismo.</summary>
    public string? EsperaHuella { get; set; }

    /// <summary>Desde cuándo va su época vigente: entre dos épocas nuevas pasan al menos unos minutos.</summary>
    public DateTime? EpocaDesdeUtc { get; set; }
}

/// <summary>
/// Una fila que se quitó de una réplica por chocar en un valor único con una que llegó en un lote, y que ese lote no traía (un código de
/// barras que pasó de un producto a otro, y el cambio del primero todavía no llega). Para el cuadre: si no vuelve, ahí se ve. Solo la
/// tabla y la llave; nunca los valores de la fila.
/// </summary>
public class FilaQuitadaPorChoque
{
    public int Id { get; set; }

    public Guid SucursalId { get; set; }

    public Guid Epoca { get; set; }

    public required string Tabla { get; set; }

    /// <summary>La llave, como arreglo JSON (la forma de <c>PorSubir.Llave</c>).</summary>
    public required string Llave { get; set; }

    public DateTime FechaUtc { get; set; }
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

    /// <summary>Dónde quedó su réplica, relativo a la carpeta de datos (nula si no llegó a tener, o si ya se borró).</summary>
    public string? Carpeta { get; set; }

    /// <summary>
    /// Cuándo se borró a mano su réplica (<c>central-apartadas --borrar</c>). La época sigue aquí: un lote tarde de ella se sigue
    /// rechazando.
    /// </summary>
    public DateTime? BorradaUtc { get; set; }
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

    /// <summary>Cuándo se avisó la primera vez.</summary>
    public DateTime FechaUtc { get; set; }

    public required string Texto { get; set; }

    /// <summary>
    /// De qué es, si es de algo que dura (<see cref="MotivosDeAviso"/>): mientras siga, cada vez que pasa otra vez se actualiza este mismo
    /// aviso (<see cref="UltimaUtc"/> y <see cref="Veces"/>) en lugar de escribir otro. Nulo para lo que pasa una vez (una época nueva).
    /// </summary>
    public string? Motivo { get; set; }

    /// <summary>Cuántas veces ha pasado mientras dura.</summary>
    public int Veces { get; set; } = 1;

    /// <summary>La última vez que pasó.</summary>
    public DateTime UltimaUtc { get; set; }

    /// <summary>Cuándo dejó de pasar (se apartó una réplica, hay disco otra vez): el siguiente es un aviso nuevo.</summary>
    public DateTime? ResueltoUtc { get; set; }
}

/// <summary>
/// Un cuadre de una sucursal (docs/propuestas/central-cuadre.md, «Cuando no coincide»): cada resumen que mandó la tienda y cómo
/// salió al compararlo con su réplica. Con ellos el central cuenta las rondas de una diferencia y sabe cuándo fue el último. Solo
/// nombres de tablas del modelo del central: nunca cuántas filas, sumas ni importes, ni un nombre que haya escrito la tienda. Del
/// día como negocio (paso 6d) guarda qué días y qué partidas no coincidieron, por nombre: nunca el número de una partida.
/// </summary>
public class CuadreDeSucursal
{
    public int Id { get; set; }

    public Guid SucursalId { get; set; }

    /// <summary>La época de la tienda cuando tomó su resumen.</summary>
    public Guid Epoca { get; set; }

    /// <summary>El cambio hasta donde iba ese resumen: el instante que se compara.</summary>
    public long Hasta { get; set; }

    /// <summary>Cuándo llegó, con la hora del central.</summary>
    public DateTime FechaUtc { get; set; }

    /// <summary>Cómo salió, con su nombre del contrato: <c>cuadra</c>, <c>distinto</c>, <c>otroInstante</c>, <c>sinComparar</c> o <c>espera</c>.</summary>
    public required string Resultado { get; set; }

    /// <summary>
    /// Las tablas que no coincidieron y, si llegaron sus tramos, en cuántos: un arreglo JSON de <c>{"tabla":…,"tramos":…}</c>
    /// (<see cref="TablaDistinta"/>).
    /// </summary>
    public string Distintas { get; set; } = "[]";

    /// <summary>
    /// Las tablas del modelo del central que no se compararon (la tienda no la mandó, o sus columnas no son las del central), como
    /// arreglo JSON de nombres.
    /// </summary>
    public string SinComparar { get; set; } = "[]";

    /// <summary>Cuántas tablas mandó la tienda que el central no conoce. Sus nombres no se guardan: los eligió ella.</summary>
    public int Desconocidas { get; set; }

    /// <summary>
    /// Las tablas cuya última comparación no coincidió, al guardar este cuadre: desde cuándo y si ya son una diferencia, como
    /// arreglo JSON de <c>{"tabla":…,"desdeUtc":…,"enDiferencia":…}</c> (<see cref="TablaQueSigue"/>). Pasa de un cuadre de la
    /// sucursal al siguiente; por eso su último cuadre no se borra aunque sea viejo.
    /// </summary>
    public string SiguenDistintas { get; set; } = "[]";

    /// <summary>La estructura que decía la tienda (su última migración); nula si mandó un cuadre que este central no lee.</summary>
    public string? Estructura { get; set; }

    /// <summary>La versión del programa de la tienda; nula igual que <see cref="Estructura"/>.</summary>
    public string? Programa { get; set; }

    /// <summary>
    /// Cuántos días como negocio se compararon en este cuadre (paso 6d). Cero: la tienda mandó sus días y no se compararon (las
    /// versiones del programa no son la misma, o el corte no se pudo armar en la tienda o sobre la réplica). Nulo: no dice nada
    /// del día (un cuadre que no se comparó, uno sin días —con tramos, o de una tienda que todavía no los manda— o uno de antes
    /// del paso 6d).
    /// </summary>
    public int? DiasComparados { get; set; }

    /// <summary>
    /// Los días que no coincidieron y, de cada uno, los nombres de sus partidas distintas: un arreglo JSON de
    /// <c>{"fecha":…,"partidas":[…]}</c> (<see cref="PapeleriaPos.Nucleo.Central.DiaDistinto"/>). Solo nombres de partidas de este
    /// programa; nunca un importe ni una cantidad. Nulo si el día no se comparó.
    /// </summary>
    public string? Dias { get; set; }

    /// <summary>
    /// Si la tienda dijo que corta en eleventa (<see cref="PapeleriaPos.Nucleo.Central.ResumenDelCuadre.Piloto"/>) en este cuadre.
    /// Nulo si es un cuadre de antes de P2 o si el resumen no se leyó completo (versión del cuadre más nueva).
    /// </summary>
    public bool? CortaEnEleventa { get; set; }

    /// <summary>
    /// Si la tienda dijo que cobra en eleventa (<see cref="PapeleriaPos.Nucleo.Central.ResumenDelCuadre.CobraEnEleventa"/>) en este
    /// cuadre. Opcional: nulo si una tienda anterior no lo manda o si es un cuadre de antes de P2; el panel entonces cuenta como si
    /// cobrara en eleventa.
    /// </summary>
    public bool? CobraEnEleventa { get; set; }
}

/// <summary>Los motivos de los avisos que duran (<see cref="AvisoDelCentral.Motivo"/>).</summary>
public static class MotivosDeAviso
{
    public const string TopeDeApartadas = "tope-de-apartadas";
    public const string PocoDisco = "poco-disco";
    public const string ReplicaDanada = "replica-danada";

    /// <summary>
    /// La réplica de una sucursal no coincide con la tienda y no se corrigió sola; se quita cuando las tablas que estaban en
    /// diferencia se compararon y coinciden.
    /// </summary>
    public const string CuadreDiferencia = "cuadre-diferencia";

    /// <summary>
    /// La réplica de una sucursal está ahí pero el cuadre no la puede leer (los lotes pueden seguir entrando); se quita cuando un
    /// cuadre la lee entera.
    /// </summary>
    public const string ReplicaSinCuadrar = "replica-sin-cuadrar";

    /// <summary>
    /// El corte del día de una sucursal no da lo mismo sobre su réplica que en la tienda, con las filas iguales; se quita cuando
    /// los días se comparan y coinciden.
    /// </summary>
    public const string CuadreDia = "cuadre-dia";
}

/// <summary>
/// Una cuenta del panel mínimo de solo consulta (docs/propuestas/central-panel.md, «3. El acceso»): no es un usuario de la tienda.
/// De su contraseña (o de la temporal de un solo uso) solo se guarda la huella PBKDF2-HMAC-SHA256 con sal y 600,000 vueltas.
/// </summary>
public class CuentaDelPanel
{
    public int Id { get; set; }

    /// <summary>Nombre único de la cuenta (normalizado en minúsculas y sin espacios alrededor).</summary>
    public required string Nombre { get; set; }

    /// <summary>Si la cuenta está habilitada; apagada deja de entrar.</summary>
    public bool Activa { get; set; } = true;

    /// <summary>La huella PBKDF2 de su contraseña propia; nula mientras solo tenga la temporal de un solo uso.</summary>
    public string? HuellaContrasena { get; set; }

    /// <summary>La huella PBKDF2 de la contraseña de un solo uso (solo sirve para poner la propia antes de <see cref="TemporalVenceUtc"/>).</summary>
    public string? HuellaTemporal { get; set; }

    /// <summary>Cuándo vence la contraseña de un solo uso (72 horas desde que se generó).</summary>
    public DateTime? TemporalVenceUtc { get; set; }

    public DateTime CreadaUtc { get; set; }

    /// <summary>Cuándo puso o cambió su contraseña propia.</summary>
    public DateTime? ContrasenaCambiadaUtc { get; set; }
}

/// <summary>
/// Permisos de una cuenta del panel sobre una sucursal (docs/propuestas/central-panel.md, «Quién ve qué»):
/// ambos vienen en «No» (<c>false</c>) de fábrica. Sin <see cref="VerSucursal"/> no se arma ningún pase.
/// </summary>
public class PermisoDelPanel
{
    public int CuentaId { get; set; }

    public Guid SucursalId { get; set; }

    /// <summary>Puede ver ventas, cortes y productos de esta sucursal.</summary>
    public bool VerSucursal { get; set; }

    /// <summary>Además puede ver costos, utilidad y margen de esta sucursal.</summary>
    public bool VerCostosYGanancia { get; set; }
}

/// <summary>
/// Rastro de cada entrada al panel en <c>central.db</c>: qué cuenta, cuándo y desde qué dirección de NetBird.
/// Se recorta a 90 días; nunca guarda contraseñas, huellas ni búsquedas.
/// </summary>
public class RastroDelPanel
{
    public int Id { get; set; }

    public int CuentaId { get; set; }

    /// <summary>El nombre real de la cuenta (nunca un texto tecleado sin comprobar).</summary>
    public required string Cuenta { get; set; }

    public DateTime FechaUtc { get; set; }

    /// <summary>La dirección desde la que entró (p. ej. IP de NetBird).</summary>
    public required string Direccion { get; set; }
}

/// <summary>
/// Una sesión activa del panel mínimo de solo consulta en <c>central.db</c> (paso P1b): vence a los 30 minutos sin uso y a las
/// 12 horas aunque se use; se borra al salir, al cambiar la contraseña (las demás sesiones), al apagar/reiniciar la cuenta o desde
/// <c>central-cuenta</c>.
/// </summary>
public class SesionDelPanel
{
    public Guid Id { get; set; }

    public int CuentaId { get; set; }

    public DateTime CreadaUtc { get; set; }

    public DateTime UltimaActividadUtc { get; set; }

    public DateTime VenceAbsolutoUtc { get; set; }

    /// <summary>La dirección desde la que se abrió la sesión (p. ej. IP de NetBird).</summary>
    public required string Direccion { get; set; }
}

/// <summary>Para <c>dotnet ef migrations add … --context CentralDbContext</c>: no se conecta a ninguna base real.</summary>
internal sealed class CentralDbContextFactory : IDesignTimeDbContextFactory<CentralDbContext>
{
    public CentralDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CentralDbContext>().UseSqlite("Data Source=diseno-central.db").Options);
}
