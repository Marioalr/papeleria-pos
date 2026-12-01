using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class BandejaDelCentral : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PorSubir",
                columns: table => new
                {
                    Cambio = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Tabla = table.Column<string>(type: "TEXT", nullable: false),
                    Llave = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PorSubir", x => x.Cambio);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PorSubir_Tabla_Llave",
                table: "PorSubir",
                columns: new[] { "Tabla", "Llave" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PorSubir");
        }
    }
}
