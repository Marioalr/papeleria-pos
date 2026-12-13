using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class HuellaEnLaBitacora : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Huella",
                table: "Bitacora",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bitacora_Huella",
                table: "Bitacora",
                column: "Huella");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Bitacora_Huella",
                table: "Bitacora");

            // Si la bandeja del central estaba puesta al regresar, su disparador de cambio nombra «Huella» y SQLite no deja quitarla sin soltarlo primero (como al rehacer la tabla).
            migrationBuilder.Sql("""DROP TRIGGER IF EXISTS "PorSubir_Bitacora_cambio";""");
            // Con el DROP COLUMN de SQLite las demás columnas se quedan con su valor por omisión (como EnContingencia).
            migrationBuilder.Sql("""ALTER TABLE "Bitacora" DROP COLUMN "Huella";""");
        }
    }
}
