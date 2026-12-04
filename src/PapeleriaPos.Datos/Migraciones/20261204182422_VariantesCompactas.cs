using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class VariantesCompactas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "VariantesCompactas",
                table: "ConfiguracionesSucursal",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sin rehacer la tabla (como «Rastreo de copias»): rehecha con el modelo de antes perdería los valores por omisión.
            migrationBuilder.Sql("""ALTER TABLE "ConfiguracionesSucursal" DROP COLUMN "VariantesCompactas";""");
        }
    }
}
