using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class ProductosAEleventa : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // El catálogo hacia eleventa cuando el POS manda en él (docs/propuestas/central-catalogo-unico.md, paso A3): la variante o el
            // departamento que un envío de tipo «Producto» o «Departamento» pone al día allá. Va encima de PapelDelInventarioEnImpresiones.
            migrationBuilder.AddColumn<Guid>(
                name: "DepartamentoId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VarianteId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_DepartamentoId",
                table: "EnviosAEleventa",
                column: "DepartamentoId");

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_VarianteId",
                table: "EnviosAEleventa",
                column: "VarianteId");

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosAEleventa_Departamentos_DepartamentoId",
                table: "EnviosAEleventa",
                column: "DepartamentoId",
                principalTable: "Departamentos",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosAEleventa_Variantes_VarianteId",
                table: "EnviosAEleventa",
                column: "VarianteId",
                principalTable: "Variantes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EnviosAEleventa_Departamentos_DepartamentoId",
                table: "EnviosAEleventa");

            migrationBuilder.DropForeignKey(
                name: "FK_EnviosAEleventa_Variantes_VarianteId",
                table: "EnviosAEleventa");

            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_DepartamentoId",
                table: "EnviosAEleventa");

            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_VarianteId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "DepartamentoId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "VarianteId",
                table: "EnviosAEleventa");
        }
    }
}
