using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class RastreoDeCopias : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProductosDeCopias",
                table: "ConfiguracionesSucursal",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RastreoDeCopias",
                table: "ConfiguracionesSucursal",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sin rehacer la tabla (como «El POS manda en el catálogo»): rehecha con el modelo de antes perdería los valores por omisión.
            migrationBuilder.Sql("""ALTER TABLE "ConfiguracionesSucursal" DROP COLUMN "RastreoDeCopias";""");
            migrationBuilder.Sql("""ALTER TABLE "ConfiguracionesSucursal" DROP COLUMN "ProductosDeCopias";""");
        }
    }
}
