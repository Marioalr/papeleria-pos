using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class ElPosMandaEnElCatalogo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // «Quién manda en el catálogo» (docs/propuestas/central-catalogo-unico.md, decisión 2): por sucursal y en la base, aparte
            // de Eleventa:Activo. Apagado: manda eleventa, como siempre.
            migrationBuilder.AddColumn<bool>(
                name: "ElPosMandaEnElCatalogo",
                table: "ConfiguracionesSucursal",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Sin rehacer la tabla (como «Mandar los conteos a eleventa»): rehecha con el modelo de antes perdería los valores por omisión.
            migrationBuilder.Sql("""ALTER TABLE "ConfiguracionesSucursal" DROP COLUMN "ElPosMandaEnElCatalogo";""");
        }
    }
}
