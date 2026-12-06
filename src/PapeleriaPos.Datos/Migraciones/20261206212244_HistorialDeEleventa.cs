using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class HistorialDeEleventa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HistorialesDeEleventa",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CompletoDesdeUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    HastaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LlegoAlInicio = table.Column<bool>(type: "INTEGER", nullable: false),
                    ActualizadoUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistorialesDeEleventa", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistorialesDeEleventa_Sucursales_SucursalId",
                        column: x => x.SucursalId,
                        principalTable: "Sucursales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HistorialesDeEleventa_SucursalId",
                table: "HistorialesDeEleventa",
                column: "SucursalId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HistorialesDeEleventa");
        }
    }
}
