using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class CargaInicialStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SectorId",
                table: "Zonas",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EnLocal",
                table: "Articulos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Zonas_SectorId",
                table: "Zonas",
                column: "SectorId",
                unique: true,
                filter: "\"SectorId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Zonas_Sectores_SectorId",
                table: "Zonas",
                column: "SectorId",
                principalTable: "Sectores",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Los sectores que ya existen reciben su ubicación, sin rehacer el plano: una zona propia (que no se dibuja) y su
            // ubicación, con un código sacado del nombre como lo genera CodigosUbicacion.DeSector («Calzado» → SEC-CALZADO).
            // No toca muebles, ubicaciones existentes ni movimientos.
            migrationBuilder.Sql("""
                DO $$
                DECLARE s record; base text; cod text; n int; zona uuid;
                BEGIN
                  FOR s IN SELECT * FROM "Sectores" ORDER BY "Nombre", "Id" LOOP
                    base := left(trim(both '-' from regexp_replace(
                      translate(upper(s."Nombre"), 'ÁÀÂÄÉÈÊËÍÌÎÏÓÒÔÖÚÙÛÜÑÇ', 'AAAAEEEEIIIIOOOOUUUUNC'), '[^A-Z0-9]+', '-', 'g')), 12);
                    base := trim(trailing '-' from base);
                    base := CASE WHEN base = '' THEN 'SECTOR' ELSE 'SEC-' || base END;
                    cod := base; n := 2;
                    WHILE EXISTS (SELECT 1 FROM "Ubicaciones" WHERE "Activa" AND "Codigo" = cod)
                       OR EXISTS (SELECT 1 FROM "Zonas" WHERE "Activa" AND "Codigo" = cod) LOOP
                      cod := base || '-' || n; n := n + 1;
                    END LOOP;
                    zona := gen_random_uuid();
                    INSERT INTO "Zonas" ("Id", "Tipo", "Nombre", "Codigo", "X", "Y", "Ancho", "Largo", "Rotacion", "Activa", "SectorId", "CreadoEn")
                    VALUES (zona, 'Sector', s."Nombre", cod, s."X", s."Y", s."Ancho", s."Largo", s."Rotacion", true, s."Id", now());
                    INSERT INTO "Ubicaciones" ("Id", "Codigo", "ZonaId", "CaraB", "Activa", "CreadaEn")
                    VALUES (gen_random_uuid(), cod, zona, false, true, now());
                  END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Zonas_Sectores_SectorId",
                table: "Zonas");

            migrationBuilder.DropIndex(
                name: "IX_Zonas_SectorId",
                table: "Zonas");

            migrationBuilder.DropColumn(
                name: "SectorId",
                table: "Zonas");

            migrationBuilder.DropColumn(
                name: "EnLocal",
                table: "Articulos");
        }
    }
}
