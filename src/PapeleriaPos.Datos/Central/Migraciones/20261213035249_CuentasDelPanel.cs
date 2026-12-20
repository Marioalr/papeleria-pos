using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Central.Migraciones
{
    /// <inheritdoc />
    public partial class CuentasDelPanel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Cuentas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Nombre = table.Column<string>(type: "TEXT", nullable: false),
                    Activa = table.Column<bool>(type: "INTEGER", nullable: false),
                    HuellaContrasena = table.Column<string>(type: "TEXT", nullable: true),
                    HuellaTemporal = table.Column<string>(type: "TEXT", nullable: true),
                    TemporalVenceUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreadaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ContrasenaCambiadaUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cuentas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RastroDelPanel",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CuentaId = table.Column<int>(type: "INTEGER", nullable: false),
                    Cuenta = table.Column<string>(type: "TEXT", nullable: false),
                    FechaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Direccion = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RastroDelPanel", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PermisosDelPanel",
                columns: table => new
                {
                    CuentaId = table.Column<int>(type: "INTEGER", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    VerSucursal = table.Column<bool>(type: "INTEGER", nullable: false),
                    VerCostosYGanancia = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PermisosDelPanel", x => new { x.CuentaId, x.SucursalId });
                    table.ForeignKey(
                        name: "FK_PermisosDelPanel_Cuentas_CuentaId",
                        column: x => x.CuentaId,
                        principalTable: "Cuentas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Cuentas_Nombre",
                table: "Cuentas",
                column: "Nombre",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RastroDelPanel_CuentaId",
                table: "RastroDelPanel",
                column: "CuentaId");

            migrationBuilder.CreateIndex(
                name: "IX_RastroDelPanel_FechaUtc",
                table: "RastroDelPanel",
                column: "FechaUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PermisosDelPanel");

            migrationBuilder.DropTable(
                name: "RastroDelPanel");

            migrationBuilder.DropTable(
                name: "Cuentas");
        }
    }
}
