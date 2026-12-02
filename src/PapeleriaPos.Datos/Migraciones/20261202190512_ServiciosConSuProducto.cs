using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class ServiciosConSuProducto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CostoDeLasHojasCentavos",
                table: "VentasLineas",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "ServicioDeImpresiones",
                table: "VentasLineas",
                type: "TEXT",
                maxLength: 40,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Con el DROP COLUMN de SQLite las demás columnas se quedan como estaban (con sus valores por omisión). Con DropColumn, EF rehacía la
            // tabla con el modelo de antes y se perdían (MigracionesTests), como en TrabajosControlPrintCobrados.
            migrationBuilder.Sql("ALTER TABLE \"VentasLineas\" DROP COLUMN \"CostoDeLasHojasCentavos\";");
            migrationBuilder.Sql("ALTER TABLE \"VentasLineas\" DROP COLUMN \"ServicioDeImpresiones\";");
        }
    }
}
