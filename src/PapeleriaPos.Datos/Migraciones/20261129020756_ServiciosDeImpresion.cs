using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class ServiciosDeImpresion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PrecioSinServicioCentavos",
                table: "TrabajosImpresion",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ServicioId",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "HistorialControlPrint",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TrabajoId = table.Column<long>(type: "INTEGER", nullable: false),
                    DetectadoUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    Documento = table.Column<string>(type: "TEXT", nullable: false),
                    Pc = table.Column<string>(type: "TEXT", nullable: false),
                    Cola = table.Column<string>(type: "TEXT", nullable: true),
                    Estado = table.Column<string>(type: "TEXT", nullable: false),
                    Paginas = table.Column<int>(type: "INTEGER", nullable: false),
                    Copias = table.Column<int>(type: "INTEGER", nullable: false),
                    Caras = table.Column<int>(type: "INTEGER", nullable: false),
                    CarasColor = table.Column<int>(type: "INTEGER", nullable: false),
                    Hojas = table.Column<int>(type: "INTEGER", nullable: false),
                    Tamano = table.Column<string>(type: "TEXT", nullable: true),
                    TipoPapel = table.Column<string>(type: "TEXT", nullable: true),
                    PrecioCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    CostoCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    Cobro = table.Column<string>(type: "TEXT", nullable: false),
                    ImportadoUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistorialControlPrint", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistorialControlPrint_Sucursales_SucursalId",
                        column: x => x.SucursalId,
                        principalTable: "Sucursales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ServiciosDeImpresion",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Clave = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Nombre = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    Nota = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    CobradoCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    PrecioImpresionCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    Sugerido = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    UsuarioId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MarcadoUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiciosDeImpresion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiciosDeImpresion_Sucursales_SucursalId",
                        column: x => x.SucursalId,
                        principalTable: "Sucursales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ServiciosDeImpresion_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TrabajosImpresion_ServicioId",
                table: "TrabajosImpresion",
                column: "ServicioId");

            migrationBuilder.CreateIndex(
                name: "IX_HistorialControlPrint_SucursalId_DetectadoUtc",
                table: "HistorialControlPrint",
                columns: new[] { "SucursalId", "DetectadoUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_HistorialControlPrint_SucursalId_TrabajoId_DetectadoUtc",
                table: "HistorialControlPrint",
                columns: new[] { "SucursalId", "TrabajoId", "DetectadoUtc" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiciosDeImpresion_SucursalId_MarcadoUtc",
                table: "ServiciosDeImpresion",
                columns: new[] { "SucursalId", "MarcadoUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ServiciosDeImpresion_UsuarioId",
                table: "ServiciosDeImpresion",
                column: "UsuarioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HistorialControlPrint");

            migrationBuilder.DropTable(
                name: "ServiciosDeImpresion");

            migrationBuilder.DropIndex(
                name: "IX_TrabajosImpresion_ServicioId",
                table: "TrabajosImpresion");

            // SQLite no las quita con DropColumn (pide rehacer la tabla, con sus miniaturas): como en «CotizacionesGuardadas». Lo marcado como
            // servicio se queda con el precio que se cobró.
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PrecioSinServicioCentavos\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"ServicioId\";");
        }
    }
}
