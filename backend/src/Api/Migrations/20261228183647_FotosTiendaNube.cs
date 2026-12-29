using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class FotosTiendaNube : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FotosTiendaNube",
                columns: table => new
                {
                    IdProducto = table.Column<long>(type: "bigint", nullable: false),
                    IdVariante = table.Column<long>(type: "bigint", nullable: false),
                    Url = table.Column<string>(type: "text", nullable: true),
                    ActualizadaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FotosTiendaNube", x => new { x.IdProducto, x.IdVariante });
                });

            migrationBuilder.CreateIndex(
                name: "IX_FotosTiendaNube_ActualizadaEn",
                table: "FotosTiendaNube",
                column: "ActualizadaEn");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FotosTiendaNube");
        }
    }
}
