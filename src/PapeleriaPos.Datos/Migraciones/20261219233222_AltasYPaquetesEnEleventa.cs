using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class AltasYPaquetesEnEleventa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Activa",
                table: "Presentaciones",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "ExistenciasInicialesEnEleventa",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvioId = table.Column<Guid>(type: "TEXT", nullable: false),
                    VarianteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProductoEleventa = table.Column<int>(type: "INTEGER", nullable: false),
                    Cantidad = table.Column<long>(type: "INTEGER", nullable: false),
                    MarcaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AjusteEleventa = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExistenciasInicialesEnEleventa", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExistenciasInicialesEnEleventa_EnviosAEleventa_EnvioId",
                        column: x => x.EnvioId,
                        principalTable: "EnviosAEleventa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ExistenciasInicialesEnEleventa_Variantes_VarianteId",
                        column: x => x.VarianteId,
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExistenciasInicialesEnEleventa_AjusteEleventa",
                table: "ExistenciasInicialesEnEleventa",
                column: "AjusteEleventa");

            migrationBuilder.CreateIndex(
                name: "IX_ExistenciasInicialesEnEleventa_EnvioId",
                table: "ExistenciasInicialesEnEleventa",
                column: "EnvioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExistenciasInicialesEnEleventa_MarcaUtc_ProductoEleventa",
                table: "ExistenciasInicialesEnEleventa",
                columns: new[] { "MarcaUtc", "ProductoEleventa" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExistenciasInicialesEnEleventa_VarianteId",
                table: "ExistenciasInicialesEnEleventa",
                column: "VarianteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExistenciasInicialesEnEleventa");

            migrationBuilder.DropColumn(
                name: "Activa",
                table: "Presentaciones");
        }
    }
}
