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
                name: "Avisos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: true),
                    FechaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Texto = table.Column<string>(type: "TEXT", nullable: false),
                    Motivo = table.Column<string>(type: "TEXT", nullable: true),
                    Veces = table.Column<int>(type: "INTEGER", nullable: false),
                    UltimaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ResueltoUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Avisos", x => x.Id);
                });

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
                name: "EpocasApartadas",
                columns: table => new
                {
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ApartadaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Carpeta = table.Column<string>(type: "TEXT", nullable: true),
                    BorradaUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EpocasApartadas", x => new { x.SucursalId, x.Epoca });
                });

            migrationBuilder.CreateTable(
                name: "FilasQuitadas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    Tabla = table.Column<string>(type: "TEXT", nullable: false),
                    Llave = table.Column<string>(type: "TEXT", nullable: false),
                    FechaUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FilasQuitadas", x => x.Id);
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
                    UltimoLoteUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EsperaDesdeUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EsperaMotivo = table.Column<string>(type: "TEXT", nullable: true),
                    EsperaLote = table.Column<string>(type: "TEXT", nullable: true),
                    EsperaHuella = table.Column<string>(type: "TEXT", nullable: true),
                    EpocaDesdeUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sucursales", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Avisos_FechaUtc",
                table: "Avisos",
                column: "FechaUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Avisos_SucursalId_Motivo_ResueltoUtc",
                table: "Avisos",
                columns: new[] { "SucursalId", "Motivo", "ResueltoUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Codigos_Huella",
                table: "Codigos",
                column: "Huella",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FilasQuitadas_SucursalId",
                table: "FilasQuitadas",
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
                name: "Avisos");

            migrationBuilder.DropTable(
                name: "Codigos");

            migrationBuilder.DropTable(
                name: "EpocasApartadas");

            migrationBuilder.DropTable(
                name: "FilasQuitadas");

            migrationBuilder.DropTable(
                name: "Sucursales");
        }
    }
}
