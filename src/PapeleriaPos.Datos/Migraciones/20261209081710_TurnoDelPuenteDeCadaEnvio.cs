using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class TurnoDelPuenteDeCadaEnvio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TurnoPropioId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_TurnoPropioId",
                table: "EnviosAEleventa",
                column: "TurnoPropioId");

            // El turno del puente que esté abierto al actualizar (o en una base de antes que se restaura): lo que se intentó mandar desde que se
            // abrió es suyo, con la regla por hora de antes, esta vez sola. Si no, la vuelta lo vería sin turnos del POS y lo cerraría (auditoría 2,
            // A11-61). Lo que nunca se intentó no tiene hora de intento; lo que no lleva turno (un ajuste, el catálogo, una recepción) no va en uno.
            // Las dos horas se guardan como texto con el mismo formato: se comparan como las compara EF.
            migrationBuilder.Sql("""
                UPDATE "EnviosAEleventa" SET "TurnoPropioId" = (
                    SELECT t."Id" FROM "TurnosPropiosDeEleventa" AS t
                    WHERE t."CerradoUtc" IS NULL AND t."InicioUtc" <= "EnviosAEleventa"."UltimoIntentoUtc"
                    ORDER BY t."InicioUtc" DESC LIMIT 1)
                WHERE "Estado" IN ('Enviada', 'Pendiente') AND "UltimoIntentoUtc" IS NOT NULL
                  AND "Tipo" NOT IN ('AjusteDeConteo', 'Producto', 'Departamento', 'Recepcion');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_TurnoPropioId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "TurnoPropioId",
                table: "EnviosAEleventa");
        }
    }
}
