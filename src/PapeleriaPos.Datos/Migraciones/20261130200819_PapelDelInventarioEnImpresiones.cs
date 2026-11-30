using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class PapelDelInventarioEnImpresiones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "PapelCostoHojaCentavos",
                table: "TrabajosImpresion",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PapelPrecioHojaCentavos",
                table: "TrabajosImpresion",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PapelProducto",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PapelVarianteId",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SQLite no las quita con DropColumn (pide rehacer la tabla, con sus miniaturas): como en «CotizacionesGuardadas».
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PapelCostoHojaCentavos\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PapelPrecioHojaCentavos\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PapelProducto\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PapelVarianteId\";");
        }
    }
}
