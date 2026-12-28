using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class ClasificacionABC : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlanesAbc",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Dias = table.Column<int>(type: "integer", nullable: false),
                    Metrica = table.Column<string>(type: "citext", nullable: false),
                    HastaA = table.Column<int>(type: "integer", nullable: false),
                    HastaB = table.Column<int>(type: "integer", nullable: false),
                    Minimo = table.Column<int>(type: "integer", nullable: false),
                    CadaDias = table.Column<int>(type: "integer", nullable: false),
                    Calculado = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanesAbc", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResultadosAbc",
                columns: table => new
                {
                    Id = table.Column<string>(type: "citext", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: true),
                    Sku = table.Column<string>(type: "citext", nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Clase = table.Column<string>(type: "citext", nullable: true),
                    Excepcion = table.Column<string>(type: "citext", nullable: true),
                    Motivo = table.Column<string>(type: "citext", nullable: true),
                    Unidades = table.Column<decimal>(type: "numeric", nullable: false),
                    Salidas = table.Column<int>(type: "integer", nullable: false),
                    Vigente = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResultadosAbc", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResultadosAbc_ArticuloId",
                table: "ResultadosAbc",
                column: "ArticuloId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanesAbc");

            migrationBuilder.DropTable(
                name: "ResultadosAbc");
        }
    }
}
