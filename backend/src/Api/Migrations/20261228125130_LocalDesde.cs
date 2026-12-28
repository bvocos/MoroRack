using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class LocalDesde : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EnLocalDesde",
                table: "Articulos",
                type: "timestamp with time zone",
                nullable: true);

            // Los que ya estaban en el local: desde la última vez que la auditoría registró que se marcaron.
            migrationBuilder.Sql("""
                UPDATE "Articulos" a SET "EnLocalDesde" = r."FechaHora"
                FROM (
                    SELECT "EntidadId", max("FechaHora") AS "FechaHora"
                    FROM "RegistrosAuditoria"
                    WHERE "Entidad" = 'Articulo' AND "DetalleJson" LIKE '%"EnLocal"%' AND "DetalleJson" LIKE '%"ahora":true%'
                    GROUP BY "EntidadId"
                ) r
                WHERE a."EnLocal" AND a."EnLocalDesde" IS NULL AND a."Id"::text = r."EntidadId";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EnLocalDesde",
                table: "Articulos");
        }
    }
}
