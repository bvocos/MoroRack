using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class AjustesDuxRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MovimientosDux",
                table: "ConteosTotales",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "VendidasSinSalir",
                table: "ConteosTotales",
                type: "numeric(14,3)",
                precision: 14,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<Guid>(
                name: "Toma",
                table: "AjustesDux",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TomadoEn",
                table: "AjustesDux",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MovimientosDux",
                table: "ConteosTotales");

            migrationBuilder.DropColumn(
                name: "VendidasSinSalir",
                table: "ConteosTotales");

            migrationBuilder.DropColumn(
                name: "Toma",
                table: "AjustesDux");

            migrationBuilder.DropColumn(
                name: "TomadoEn",
                table: "AjustesDux");
        }
    }
}
