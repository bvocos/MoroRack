using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class RecepcionesStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RecepcionId",
                table: "Movimientos",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Recepciones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Origen = table.Column<string>(type: "citext", nullable: false),
                    Referencia = table.Column<string>(type: "citext", nullable: false),
                    UbicacionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Estado = table.Column<string>(type: "citext", nullable: false),
                    Actualizada = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Responsable = table.Column<string>(type: "citext", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recepciones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Recepciones_Ubicaciones_UbicacionId",
                        column: x => x.UbicacionId,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LineasRecepcion",
                columns: table => new
                {
                    RecepcionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: false),
                    Esperada = table.Column<decimal>(type: "numeric", nullable: false),
                    Recibida = table.Column<decimal>(type: "numeric", nullable: false),
                    Controlada = table.Column<decimal>(type: "numeric", nullable: false),
                    Danada = table.Column<decimal>(type: "numeric", nullable: false),
                    Almacenada = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineasRecepcion", x => new { x.RecepcionId, x.ArticuloId });
                    table.ForeignKey(
                        name: "FK_LineasRecepcion_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasRecepcion_Recepciones_RecepcionId",
                        column: x => x.RecepcionId,
                        principalTable: "Recepciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_RecepcionId",
                table: "Movimientos",
                column: "RecepcionId");

            migrationBuilder.CreateIndex(
                name: "IX_LineasRecepcion_ArticuloId",
                table: "LineasRecepcion",
                column: "ArticuloId");

            migrationBuilder.CreateIndex(
                name: "IX_Recepciones_Origen_Referencia",
                table: "Recepciones",
                columns: new[] { "Origen", "Referencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recepciones_UbicacionId",
                table: "Recepciones",
                column: "UbicacionId");

            migrationBuilder.AddForeignKey(
                name: "FK_Movimientos_Recepciones_RecepcionId",
                table: "Movimientos",
                column: "RecepcionId",
                principalTable: "Recepciones",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Movimientos_Recepciones_RecepcionId",
                table: "Movimientos");

            migrationBuilder.DropTable(
                name: "LineasRecepcion");

            migrationBuilder.DropTable(
                name: "Recepciones");

            migrationBuilder.DropIndex(
                name: "IX_Movimientos_RecepcionId",
                table: "Movimientos");

            migrationBuilder.DropColumn(
                name: "RecepcionId",
                table: "Movimientos");
        }
    }
}
