using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class ContenedoresRemovibles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Ubicaciones_EstanteriaOZona",
                table: "Ubicaciones");

            migrationBuilder.AddColumn<bool>(
                name: "EsContenedor",
                table: "Ubicaciones",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Contenedores",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    NichoId = table.Column<Guid>(type: "uuid", nullable: true),
                    Tipo = table.Column<string>(type: "citext", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: false),
                    Alto = table.Column<double>(type: "double precision", nullable: false),
                    Fondo = table.Column<double>(type: "double precision", nullable: false),
                    X = table.Column<double>(type: "double precision", nullable: false),
                    Z = table.Column<double>(type: "double precision", nullable: false),
                    Apilable = table.Column<bool>(type: "boolean", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contenedores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contenedores_Ubicaciones_Id",
                        column: x => x.Id,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Contenedores_Ubicaciones_NichoId",
                        column: x => x.NichoId,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Ubicaciones_EstanteriaOZona",
                table: "Ubicaciones",
                sql: "num_nonnulls(\"EstanteriaId\", \"ZonaId\") + \"EsContenedor\"::int = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Contenedores_NichoId",
                table: "Contenedores",
                column: "NichoId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Contenedores");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Ubicaciones_EstanteriaOZona",
                table: "Ubicaciones");

            migrationBuilder.DropColumn(
                name: "EsContenedor",
                table: "Ubicaciones");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Ubicaciones_EstanteriaOZona",
                table: "Ubicaciones",
                sql: "(\"EstanteriaId\" IS NULL) <> (\"ZonaId\" IS NULL)");
        }
    }
}
