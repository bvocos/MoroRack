using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class PrimeraVezLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PrimeraVezLocal",
                table: "Articulos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UltimaVezLocal",
                table: "Articulos",
                type: "timestamp with time zone",
                nullable: true);

            // Lo anterior, desde la auditoría: cada vez que pasó al local, sin las quitadas ni las deshechas.
            // Copia de NuncaExhibidos.SqlCompletar del momento: la migración no cambia si después cambia el código.
            migrationBuilder.Sql("""
            UPDATE "Articulos" a SET
                "PrimeraVezLocal" = LEAST(COALESCE(a."PrimeraVezLocal", r."Primera"), r."Primera"),
                "UltimaVezLocal" = GREATEST(COALESCE(a."UltimaVezLocal", r."Ultima"), r."Ultima")
            FROM (
                SELECT m."EntidadId", min(m."FechaHora") AS "Primera", max(m."FechaHora") AS "Ultima"
                FROM "RegistrosAuditoria" m
                WHERE m."Entidad" = 'Articulo' AND m."Accion" IN ('Cambio', 'Guardado en el local', 'Pasó al local')
                  AND m."DetalleJson" LIKE '%"EnLocal"%' AND m."DetalleJson" LIKE '%"ahora":true%' AND m."DetalleJson" NOT LIKE '%"yaEstaba":true%'
                  -- Una lectura de «Guardar en el LOCAL» deshecha fue un error: no cuenta.
                  AND NOT (m."Accion" = 'Guardado en el local' AND EXISTS (
                      SELECT 1 FROM "RegistrosAuditoria" d
                      WHERE d."Entidad" = 'Articulo' AND d."EntidadId" = m."EntidadId" AND d."Accion" = 'Deshecho: guardado en el local'
                        AND position(substring(m."DetalleJson" from '"idLectura":"[0-9a-fA-F-]+"') in d."DetalleJson") > 0))
                  -- Un «Pasar al local» cuyo retiro se deshizo tampoco cuenta.
                  AND NOT (m."Accion" = 'Pasó al local' AND EXISTS (
                      SELECT 1 FROM "Movimientos" mo JOIN "Movimientos" dd ON dd."DeshaceId" = mo."Id"
                      WHERE mo."IdLectura" IS NOT NULL AND position('"idLectura":"' || mo."IdLectura"::text || '"' in m."DetalleJson") > 0))
                GROUP BY m."EntidadId"
            ) r
            WHERE a."Id"::text = r."EntidadId";
            UPDATE "Articulos" SET "PrimeraVezLocal" = COALESCE("EnLocalDesde", now()), "UltimaVezLocal" = COALESCE("EnLocalDesde", now())
            WHERE "EnLocal" AND "PrimeraVezLocal" IS NULL;
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrimeraVezLocal",
                table: "Articulos");

            migrationBuilder.DropColumn(
                name: "UltimaVezLocal",
                table: "Articulos");
        }
    }
}
