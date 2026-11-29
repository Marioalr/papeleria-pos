using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class CopiasDetectadas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ContadorCopias",
                table: "LecturasImpresora",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ContadorCopiasColor",
                table: "LecturasImpresora",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Hojas",
                table: "LecturasImpresora",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SQLite no las quita con DropColumn (pide rehacer la tabla): como en «CotizacionesGuardadas».
            migrationBuilder.Sql("ALTER TABLE \"LecturasImpresora\" DROP COLUMN \"ContadorCopias\";");
            migrationBuilder.Sql("ALTER TABLE \"LecturasImpresora\" DROP COLUMN \"ContadorCopiasColor\";");
            migrationBuilder.Sql("ALTER TABLE \"LecturasImpresora\" DROP COLUMN \"Hojas\";");
        }
    }
}
