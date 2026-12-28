using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class InventariosCiclicos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JornadasCiclicas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Criterio = table.Column<string>(type: "citext", nullable: false),
                    Valor = table.Column<string>(type: "citext", nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    OperarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operario = table.Column<string>(type: "citext", nullable: false),
                    Fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    Dias = table.Column<int>(type: "integer", nullable: false),
                    Estado = table.Column<string>(type: "citext", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JornadasCiclicas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConteoCiclico",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JornadaId = table.Column<Guid>(type: "uuid", nullable: false),
                    UbicacionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Lugar = table.Column<string>(type: "citext", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: true),
                    Producto = table.Column<string>(type: "citext", nullable: false),
                    Saldo = table.Column<decimal>(type: "numeric", nullable: false),
                    Cantidad = table.Column<decimal>(type: "numeric", nullable: true),
                    Completa = table.Column<bool>(type: "boolean", nullable: false),
                    Recontar = table.Column<bool>(type: "boolean", nullable: false),
                    ContadaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ContadaPor = table.Column<Guid>(type: "uuid", nullable: true),
                    Usuario = table.Column<string>(type: "citext", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConteoCiclico", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConteoCiclico_JornadasCiclicas_JornadaId",
                        column: x => x.JornadaId,
                        principalTable: "JornadasCiclicas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ConteoCiclico_JornadaId_UbicacionId_ArticuloId",
                table: "ConteoCiclico",
                columns: new[] { "JornadaId", "UbicacionId", "ArticuloId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JornadasCiclicas_OperarioId_Fecha",
                table: "JornadasCiclicas",
                columns: new[] { "OperarioId", "Fecha" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConteoCiclico");

            migrationBuilder.DropTable(
                name: "JornadasCiclicas");
        }
    }
}
