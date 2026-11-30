using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PapeleriaPos.Datos.Migraciones
{
    /// <inheritdoc />
    public partial class IdentidadDeLaInstalacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Instalacion",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    SucursalId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Epoca = table.Column<Guid>(type: "TEXT", nullable: false),
                    EpocaDesdeUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Instalacion", x => x.Id);
                    table.CheckConstraint("CK_Instalacion_Unica", "\"Id\" = 1");
                    table.ForeignKey(
                        name: "FK_Instalacion_Sucursales_SucursalId",
                        column: x => x.SucursalId,
                        principalTable: "Sucursales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Instalacion_SucursalId",
                table: "Instalacion",
                column: "SucursalId");

            // Las bases que ya tienen tienda: la sucursal de su caja principal (la de la PC del servicio); sin ella, la «M» y luego por
            // nombre, lo que tomaba la lectura de eleventa. La época, un GUID nuevo en mayúsculas, como guarda los GUID el POS (como en
            // «VariasImpresoras»). Una base sin sucursal (la tienda nueva) queda sin fila hasta que se cree.
            migrationBuilder.Sql("""
                INSERT INTO "Instalacion" ("Id", "SucursalId", "Epoca", "EpocaDesdeUtc")
                SELECT 1, s."Id",
                    upper(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-'
                        || substr('89AB', 1 + (abs(random()) % 4), 1) || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))),
                    strftime('%Y-%m-%d %H:%M:%S', 'now')
                FROM "Sucursales" AS s
                ORDER BY EXISTS (SELECT 1 FROM "Cajas" AS c WHERE c."SucursalId" = s."Id" AND c."EsPrincipal" AND c."Activa") DESC,
                    s."Clave" <> 'M', s."Nombre"
                LIMIT 1;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Instalacion");
        }
    }
}
