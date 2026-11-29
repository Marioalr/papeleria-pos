using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class PrecioCambiadoDeImpresiones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "NotaDelPrecio",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "PrecioAntesDelCambioCentavos",
                table: "TrabajosImpresion",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PrecioCambiadoPorId",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PrecioCambiadoUtc",
                table: "TrabajosImpresion",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SQLite no las quita con DropColumn (pide rehacer la tabla, con sus miniaturas): como en «CotizacionesGuardadas». Lo que tenía el
            // precio cambiado se queda con ese precio.
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"NotaDelPrecio\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PrecioAntesDelCambioCentavos\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PrecioCambiadoPorId\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"PrecioCambiadoUtc\";");
        }
    }
}
