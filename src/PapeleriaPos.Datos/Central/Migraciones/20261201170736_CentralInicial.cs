using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Central.Migraciones
{
    /// <inheritdoc />
    public partial class CentralInicial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Codigos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Huella = table.Column<string>(type: "TEXT", nullable: false),
                    CreadoUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    VenceUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UsadoUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Reenlaza = table.Column<Guid>(type: "TEXT", nullable: true),
                    Fallidos = table.Column<int>(type: "INTEGER", nullable: false),
                    Anulado = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Codigos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Cuarentena",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    Protocolo = table.Column<int>(type: "INTEGER", nullable: false),
                    Estructura = table.Column<string>(type: "TEXT", nullable: false),
                    Desde = table.Column<long>(type: "INTEGER", nullable: false),
                    Hasta = table.Column<long>(type: "INTEGER", nullable: false),
                    Motivo = table.Column<string>(type: "TEXT", nullable: false),
                    Archivo = table.Column<string>(type: "TEXT", nullable: false),
                    Huella = table.Column<string>(type: "TEXT", nullable: false),
                    RecibidoUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResueltoUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Resultado = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cuarentena", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EpocasApartadas",
                columns: table => new
                {
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ApartadaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Carpeta = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpocasApartadas", x => x.Epoca);
                });

            migrationBuilder.CreateTable(
                name: "Sucursales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Nombre = table.Column<string>(type: "TEXT", nullable: false),
                    HuellaDeLlave = table.Column<string>(type: "TEXT", nullable: false),
                    EnlazadaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: true),
                    UltimoLoteUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sucursales", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Codigos_Huella",
                table: "Codigos",
                column: "Huella",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cuarentena_SucursalId_Huella",
                table: "Cuarentena",
                columns: new[] { "SucursalId", "Huella" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EpocasApartadas_SucursalId",
                table: "EpocasApartadas",
                column: "SucursalId");

            migrationBuilder.CreateIndex(
                name: "IX_Sucursales_HuellaDeLlave",
                table: "Sucursales",
                column: "HuellaDeLlave",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Codigos");

            migrationBuilder.DropTable(
                name: "Cuarentena");

            migrationBuilder.DropTable(
                name: "EpocasApartadas");

            migrationBuilder.DropTable(
                name: "Sucursales");
        }
    }
}
