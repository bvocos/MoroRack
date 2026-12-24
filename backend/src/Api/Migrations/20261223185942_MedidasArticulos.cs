using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class MedidasArticulos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MedidasArticulos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: true),
                    Alto = table.Column<double>(type: "double precision", nullable: true),
                    Fondo = table.Column<double>(type: "double precision", nullable: true),
                    PesoKg = table.Column<double>(type: "double precision", nullable: true),
                    Origen = table.Column<string>(type: "citext", nullable: false),
                    Giro = table.Column<bool>(type: "boolean", nullable: false),
                    Capas = table.Column<int>(type: "integer", nullable: true),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MedidasArticulos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MedidasArticulos_Articulos_Id",
                        column: x => x.Id,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MedidasArticulos");
        }
    }
}
