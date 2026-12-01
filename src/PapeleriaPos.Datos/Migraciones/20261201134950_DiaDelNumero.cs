using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class DiaDelNumero : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "DiaDelNumero",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DiaDelNumero",
                table: "TrabajosControlPrintCobrados",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DiaDelNumero",
                table: "HistorialControlPrint",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DiaDelNumero",
                table: "CotizacionesImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrabajosImpresion_SinNumero",
                table: "TrabajosImpresion",
                column: "DiaDelNumero",
                filter: "\"DiaDelNumero\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TrabajosControlPrintCobrados_SinNumero",
                table: "TrabajosControlPrintCobrados",
                column: "DiaDelNumero",
                filter: "\"DiaDelNumero\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_HistorialControlPrint_SinNumero",
                table: "HistorialControlPrint",
                column: "DiaDelNumero",
                filter: "\"DiaDelNumero\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CotizacionesImpresion_SinNumero",
                table: "CotizacionesImpresion",
                column: "DiaDelNumero",
                filter: "\"DiaDelNumero\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TrabajosImpresion_SinNumero",
                table: "TrabajosImpresion");

            migrationBuilder.DropIndex(
                name: "IX_TrabajosControlPrintCobrados_SinNumero",
                table: "TrabajosControlPrintCobrados");

            migrationBuilder.DropIndex(
                name: "IX_HistorialControlPrint_SinNumero",
                table: "HistorialControlPrint");

            migrationBuilder.DropIndex(
                name: "IX_CotizacionesImpresion_SinNumero",
                table: "CotizacionesImpresion");

            // Sin rehacer las tablas (la costumbre del repo): SQLite quita la columna en su lugar.
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"DiaDelNumero\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosControlPrintCobrados\" DROP COLUMN \"DiaDelNumero\";");
            migrationBuilder.Sql("ALTER TABLE \"HistorialControlPrint\" DROP COLUMN \"DiaDelNumero\";");
            migrationBuilder.Sql("ALTER TABLE \"CotizacionesImpresion\" DROP COLUMN \"DiaDelNumero\";");
        }
    }
}
