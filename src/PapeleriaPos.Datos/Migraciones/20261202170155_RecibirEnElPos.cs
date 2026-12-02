using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class RecibirEnElPos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Recibir mercancía en el POS con eleventa (docs/propuestas/recibir-mercancia-con-eleventa.md, R2): el interruptor de la sucursal
            // (apagado), la compra o la entrada de cada recepción en la bandeja y, de cada producto, lo que llegó, su marca y su recibo en
            // eleventa (RecepcionesEnEleventa, que no viaja al central).
            migrationBuilder.AddColumn<Guid>(
                name: "CompraId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EntradaInventarioId",
                table: "EnviosAEleventa",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RecibirEnElPos",
                table: "ConfiguracionesSucursal",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "RecepcionesEnEleventa",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvioId = table.Column<Guid>(type: "TEXT", nullable: false),
                    VarianteId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProductoEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    Cantidad = table.Column<long>(type: "INTEGER", nullable: false),
                    CostoCentavos = table.Column<long>(type: "INTEGER", nullable: false),
                    CostoCapturado = table.Column<bool>(type: "INTEGER", nullable: false),
                    MarcaUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ReciboEleventa = table.Column<int>(type: "INTEGER", nullable: true),
                    NoEstaEnEleventa = table.Column<bool>(type: "INTEGER", nullable: false),
                    QuitadoUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    QuitoId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecepcionesEnEleventa", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecepcionesEnEleventa_EnviosAEleventa_EnvioId",
                        column: x => x.EnvioId,
                        principalTable: "EnviosAEleventa",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_RecepcionesEnEleventa_Variantes_VarianteId",
                        column: x => x.VarianteId,
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_CompraId",
                table: "EnviosAEleventa",
                column: "CompraId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EnviosAEleventa_EntradaInventarioId",
                table: "EnviosAEleventa",
                column: "EntradaInventarioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecepcionesEnEleventa_EnvioId",
                table: "RecepcionesEnEleventa",
                column: "EnvioId");

            migrationBuilder.CreateIndex(
                name: "IX_RecepcionesEnEleventa_MarcaUtc_ProductoEleventa",
                table: "RecepcionesEnEleventa",
                columns: new[] { "MarcaUtc", "ProductoEleventa" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecepcionesEnEleventa_ReciboEleventa",
                table: "RecepcionesEnEleventa",
                column: "ReciboEleventa");

            migrationBuilder.CreateIndex(
                name: "IX_RecepcionesEnEleventa_VarianteId",
                table: "RecepcionesEnEleventa",
                column: "VarianteId");

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosAEleventa_Compras_CompraId",
                table: "EnviosAEleventa",
                column: "CompraId",
                principalTable: "Compras",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EnviosAEleventa_EntradasInventario_EntradaInventarioId",
                table: "EnviosAEleventa",
                column: "EntradaInventarioId",
                principalTable: "EntradasInventario",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EnviosAEleventa_Compras_CompraId",
                table: "EnviosAEleventa");

            migrationBuilder.DropForeignKey(
                name: "FK_EnviosAEleventa_EntradasInventario_EntradaInventarioId",
                table: "EnviosAEleventa");

            migrationBuilder.DropTable(
                name: "RecepcionesEnEleventa");

            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_CompraId",
                table: "EnviosAEleventa");

            migrationBuilder.DropIndex(
                name: "IX_EnviosAEleventa_EntradaInventarioId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "CompraId",
                table: "EnviosAEleventa");

            migrationBuilder.DropColumn(
                name: "EntradaInventarioId",
                table: "EnviosAEleventa");

            // Sin rehacer la tabla (como «El POS manda en el catálogo»): rehecha con el modelo de antes perdería los valores por omisión.
            migrationBuilder.Sql("""ALTER TABLE "ConfiguracionesSucursal" DROP COLUMN "RecibirEnElPos";""");
        }
    }
}
