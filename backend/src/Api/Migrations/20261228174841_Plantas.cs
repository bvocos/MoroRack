using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class Plantas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PlantaId",
                table: "Zonas",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("de905170-0000-0000-0000-000000000001"));

            migrationBuilder.AddColumn<Guid>(
                name: "PlantaId",
                table: "Ubicaciones",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("de905170-0000-0000-0000-000000000001"));

            migrationBuilder.AddColumn<Guid>(
                name: "PlantaId",
                table: "Sectores",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("de905170-0000-0000-0000-000000000001"));

            migrationBuilder.AddColumn<Guid>(
                name: "PlantaId",
                table: "Estanterias",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("de905170-0000-0000-0000-000000000001"));

            migrationBuilder.CreateTable(
                name: "Plantas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Establecimiento = table.Column<string>(type: "citext", nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Orden = table.Column<int>(type: "integer", nullable: false),
                    Elevacion = table.Column<double>(type: "double precision", nullable: false),
                    ConexionX = table.Column<double>(type: "double precision", nullable: true),
                    ConexionY = table.Column<double>(type: "double precision", nullable: true),
                    Archivada = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plantas", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "Plantas",
                columns: new[] { "Id", "Archivada", "ConexionX", "ConexionY", "Elevacion", "Establecimiento", "Nombre", "Orden" },
                values: new object[] { new Guid("de905170-0000-0000-0000-000000000001"), false, null, null, 0.0, "Principal", "Planta baja", 0 });

            migrationBuilder.CreateIndex(
                name: "IX_Zonas_PlantaId",
                table: "Zonas",
                column: "PlantaId");

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_PlantaId",
                table: "Ubicaciones",
                column: "PlantaId");

            migrationBuilder.CreateIndex(
                name: "IX_Sectores_PlantaId",
                table: "Sectores",
                column: "PlantaId");

            migrationBuilder.CreateIndex(
                name: "IX_Estanterias_PlantaId",
                table: "Estanterias",
                column: "PlantaId");

            migrationBuilder.AddForeignKey(
                name: "FK_Estanterias_Plantas_PlantaId",
                table: "Estanterias",
                column: "PlantaId",
                principalTable: "Plantas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Planos_Plantas_Id",
                table: "Planos",
                column: "Id",
                principalTable: "Plantas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Sectores_Plantas_PlantaId",
                table: "Sectores",
                column: "PlantaId",
                principalTable: "Plantas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ubicaciones_Plantas_PlantaId",
                table: "Ubicaciones",
                column: "PlantaId",
                principalTable: "Plantas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Zonas_Plantas_PlantaId",
                table: "Zonas",
                column: "PlantaId",
                principalTable: "Plantas",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Estanterias_Plantas_PlantaId",
                table: "Estanterias");

            migrationBuilder.DropForeignKey(
                name: "FK_Planos_Plantas_Id",
                table: "Planos");

            migrationBuilder.DropForeignKey(
                name: "FK_Sectores_Plantas_PlantaId",
                table: "Sectores");

            migrationBuilder.DropForeignKey(
                name: "FK_Ubicaciones_Plantas_PlantaId",
                table: "Ubicaciones");

            migrationBuilder.DropForeignKey(
                name: "FK_Zonas_Plantas_PlantaId",
                table: "Zonas");

            migrationBuilder.DropTable(
                name: "Plantas");

            migrationBuilder.DropIndex(
                name: "IX_Zonas_PlantaId",
                table: "Zonas");

            migrationBuilder.DropIndex(
                name: "IX_Ubicaciones_PlantaId",
                table: "Ubicaciones");

            migrationBuilder.DropIndex(
                name: "IX_Sectores_PlantaId",
                table: "Sectores");

            migrationBuilder.DropIndex(
                name: "IX_Estanterias_PlantaId",
                table: "Estanterias");

            migrationBuilder.DropColumn(
                name: "PlantaId",
                table: "Zonas");

            migrationBuilder.DropColumn(
                name: "PlantaId",
                table: "Ubicaciones");

            migrationBuilder.DropColumn(
                name: "PlantaId",
                table: "Sectores");

            migrationBuilder.DropColumn(
                name: "PlantaId",
                table: "Estanterias");
        }
    }
}
