using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class TurnoPropioDeEleventa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TurnosPropiosDeEleventa",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CajaEleventa = table.Column<int>(type: "INTEGER", nullable: false),
                    InicioUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    FondoCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    TurnoEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    CerradoUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TurnosPropiosDeEleventa", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TurnosPropiosDeEleventa_CajaEleventa_CerradoUtc",
                table: "TurnosPropiosDeEleventa",
                columns: new[] { "CajaEleventa", "CerradoUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TurnosPropiosDeEleventa");
        }
    }
}
