using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class AperturaPaqueteEnEleventa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AperturaPaqueteId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AperturasEnEleventa",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvioId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OrigenId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DestinoId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProductoOrigenEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    ProductoDestinoEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    CantidadOrigen = table.Column<long>(type: "INTEGER", nullable: false),
                    CantidadDestino = table.Column<long>(type: "INTEGER", nullable: false),
                    MarcaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    AjusteOrigenEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    AjusteDestinoEleventa = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AperturasEnEleventa", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AperturasEnEleventa_EnviosAEleventa_EnvioId",
                        column: x => x.EnvioId,
                        principalTable: "EnviosAEleventa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AperturasEnEleventa_Variantes_DestinoId",
                        column: x => x.DestinoId,
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AperturasEnEleventa_Variantes_OrigenId",
                        column: x => x.OrigenId,
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_AperturaPaqueteId",
                table: "EnviosAEleventa",
                column: "AperturaPaqueteId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_AjusteDestinoEleventa",
                table: "AperturasEnEleventa",
                column: "AjusteDestinoEleventa");

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_AjusteOrigenEleventa",
                table: "AperturasEnEleventa",
                column: "AjusteOrigenEleventa");

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_DestinoId",
                table: "AperturasEnEleventa",
                column: "DestinoId");

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_EnvioId",
                table: "AperturasEnEleventa",
                column: "EnvioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_MarcaUtc",
                table: "AperturasEnEleventa",
                column: "MarcaUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AperturasEnEleventa_OrigenId",
                table: "AperturasEnEleventa",
                column: "OrigenId");

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosAEleventa_AperturasPaquete_AperturaPaqueteId",
                table: "EnviosAEleventa",
                column: "AperturaPaqueteId",
                principalTable: "AperturasPaquete",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EnviosAEleventa_AperturasPaquete_AperturaPaqueteId",
                table: "EnviosAEleventa");

            migrationBuilder.DropTable(
                name: "AperturasEnEleventa");

            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_AperturaPaqueteId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "AperturaPaqueteId",
                table: "EnviosAEleventa");
        }
    }
}
