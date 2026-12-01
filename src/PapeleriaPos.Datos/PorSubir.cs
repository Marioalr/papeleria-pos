using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace PapeleriaPos.Datos;

/// <summary>
/// Una fila de esta base que falta subir al central (docs/propuestas/central-subida-y-cuadre.md, decisión 3): de qué tabla, su
/// llave y el número de cambio con que se marcó. No guarda la fila: al subir se lee como esté en ese momento, y si ya no está
/// sube «se borró». La escriben los disparadores de la base (<see cref="BandejaDelCentral"/>), en la misma transacción que el
/// dato; nadie más la toca.
/// <para>
/// Una fila que vuelve a cambiar mientras espera no se repite: se le pone un número nuevo. Así la bandeja no crece con los
/// cambios repetidos, y lo que cambió después de leerse para un lote se queda (su número ya es mayor que el confirmado).
/// </para>
/// </summary>
public class PorSubir
{
    /// <summary>
    /// El número de cambio: solo crece, en toda la vida de la base, aunque la bandeja se vacíe (SQLite lo lleva en
    /// <c>sqlite_sequence</c>, por el AUTOINCREMENT). Si retrocede es que se restauró un respaldo viejo: el central lo nota.
    /// <para>
    /// Cuidado con una migración futura que rehaga esta tabla (SQLite la copia a una nueva para muchos cambios): si la bandeja
    /// está vacía, la nueva arranca su <c>sqlite_sequence</c> en 0 y el número retrocede, como si fuera un respaldo viejo. Esa
    /// migración tiene que copiar también el número (<c>UPDATE sqlite_sequence</c>) o avisarle al central.
    /// </para>
    /// </summary>
    public long Cambio { get; set; }

    /// <summary>La tabla, con su nombre en la base («Ventas», «Productos»…): el mismo en la réplica.</summary>
    public required string Tabla { get; set; }

    /// <summary>
    /// La llave de la fila: un arreglo JSON con los valores de su llave primaria, en el orden del modelo
    /// (<c>["0F1E…"]</c>, o <c>["sucursal","variante"]</c> en las existencias). Los Guid van como los guarda la base.
    /// </summary>
    public required string Llave { get; set; }
}

internal sealed class PorSubirConfiguracion : IEntityTypeConfiguration<PorSubir>
{
    public void Configure(EntityTypeBuilder<PorSubir> builder)
    {
        builder.ToTable(BandejaDelCentral.Tabla);
        builder.HasKey(p => p.Cambio);
        // AUTOINCREMENT, no solo INTEGER PRIMARY KEY: sin él SQLite reusa el número más alto si se borra (al vaciarse la bandeja).
        builder.Property(p => p.Cambio).ValueGeneratedOnAdd().HasAnnotation("Sqlite:Autoincrement", true);
        builder.Property(p => p.Tabla).IsRequired();
        builder.Property(p => p.Llave).IsRequired();
        builder.HasIndex(p => new { p.Tabla, p.Llave }).IsUnique();
    }
}
