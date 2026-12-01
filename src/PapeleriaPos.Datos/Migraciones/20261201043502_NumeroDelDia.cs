using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class NumeroDelDia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "NumeroDelDia",
                table: "TrabajosImpresion",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NumeroDelDia",
                table: "TrabajosControlPrintCobrados",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NumeroDelDia",
                table: "HistorialControlPrint",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NumeroDelDia",
                table: "CotizacionesImpresion",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // SQLite no las quita con DropColumn (pide rehacer la tabla, con sus miniaturas): como en «PrecioCambiadoDeImpresiones».
            migrationBuilder.Sql("ALTER TABLE \"TrabajosImpresion\" DROP COLUMN \"NumeroDelDia\";");
            migrationBuilder.Sql("ALTER TABLE \"TrabajosControlPrintCobrados\" DROP COLUMN \"NumeroDelDia\";");
            migrationBuilder.Sql("ALTER TABLE \"HistorialControlPrint\" DROP COLUMN \"NumeroDelDia\";");
            migrationBuilder.Sql("ALTER TABLE \"CotizacionesImpresion\" DROP COLUMN \"NumeroDelDia\";");
        }
    }
}
