using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Central.Migraciones
{
    /// <inheritdoc />
    public partial class CuadresDelCentral : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Cuadres",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    Hasta = table.Column<long>(type: "INTEGER", nullable: false),
                    FechaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Resultado = table.Column<string>(type: "TEXT", nullable: false),
                    Distintas = table.Column<string>(type: "TEXT", nullable: false),
                    SinComparar = table.Column<string>(type: "TEXT", nullable: false),
                    Desconocidas = table.Column<int>(type: "INTEGER", nullable: false),
                    SiguenDistintas = table.Column<string>(type: "TEXT", nullable: false),
                    Estructura = table.Column<string>(type: "TEXT", nullable: true),
                    Programa = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cuadres", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Cuadres_FechaUtc",
                table: "Cuadres",
                column: "FechaUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Cuadres_SucursalId",
                table: "Cuadres",
                column: "SucursalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Cuadres");
        }
    }
}
