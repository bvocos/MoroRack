using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class EstadosTiendaNube : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RelecturaEn",
                table: "RevisionesTiendaNube",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EnvioTiendaDesde",
                table: "Pedidos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EstadoDesde",
                table: "Pedidos",
                type: "timestamp with time zone",
                nullable: true);

            // Sólo completa las columnas nuevas de los pedidos que ya estaban: desde cuándo tienen ese envío en Tienda Nube
            // (sin embalar: desde el pago; si no, la última modificación leída). «Desde cuándo en su estado» se estima al leer.
            migrationBuilder.Sql("""
                UPDATE "Pedidos" SET "EnvioTiendaDesde" = CASE
                    WHEN "EnvioTienda" IS NULL OR "EnvioTienda" = 'unpacked' THEN COALESCE("PagadoEn", "CreadoEnTienda")
                    ELSE "ModificadoEnTienda" END;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RelecturaEn",
                table: "RevisionesTiendaNube");

            migrationBuilder.DropColumn(
                name: "EnvioTiendaDesde",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "EstadoDesde",
                table: "Pedidos");
        }
    }
}
