using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class RechazosDelCatalogo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Los rechazos de eleventa de lo del catálogo, en el renglón de la bandeja (docs/propuestas/central-catalogo-unico.md, «Pendientes
            // del paso A4»; dueño, 2026-12-02: «lo más seguro»): un reinicio del servicio ya no los vuelve a contar desde cero. Va encima de
            // ProductosAEleventa.
            migrationBuilder.AddColumn<int>(
                name: "Rechazos",
                table: "EnviosAEleventa",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Rechazos",
                table: "EnviosAEleventa");
        }
    }
}
