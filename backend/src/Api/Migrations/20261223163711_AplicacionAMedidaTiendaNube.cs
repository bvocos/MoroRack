using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class AplicacionAMedidaTiendaNube : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UltimaExitosaEn",
                table: "RevisionesTiendaNube",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Modo",
                table: "ConexionesTiendaNube",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                // Lo conectado hasta ahora fue con el portal de socios (OAuth).
                defaultValue: "Portal");

            migrationBuilder.AddColumn<string>(
                name: "NombreTienda",
                table: "ConexionesTiendaNube",
                type: "text",
                nullable: true);

            // La última revisión que no dio error ya fue exitosa.
            migrationBuilder.Sql("""UPDATE "RevisionesTiendaNube" SET "UltimaExitosaEn" = "UltimaRevisionEn" WHERE "UltimoError" IS NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UltimaExitosaEn",
                table: "RevisionesTiendaNube");

            migrationBuilder.DropColumn(
                name: "Modo",
                table: "ConexionesTiendaNube");

            migrationBuilder.DropColumn(
                name: "NombreTienda",
                table: "ConexionesTiendaNube");
        }
    }
}
