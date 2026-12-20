using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Central.Migraciones
{
    /// <inheritdoc />
    public partial class SesionesDelPanel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SesionesDelPanel",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CuentaId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreadaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UltimaActividadUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    VenceAbsolutoUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Direccion = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SesionesDelPanel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SesionesDelPanel_Cuentas_CuentaId",
                        column: x => x.CuentaId,
                        principalTable: "Cuentas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SesionesDelPanel_CuentaId",
                table: "SesionesDelPanel",
                column: "CuentaId");

            migrationBuilder.CreateIndex(
                name: "IX_SesionesDelPanel_VenceAbsolutoUtc",
                table: "SesionesDelPanel",
                column: "VenceAbsolutoUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SesionesDelPanel");
        }
    }
}
