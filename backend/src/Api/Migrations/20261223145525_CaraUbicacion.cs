using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class CaraUbicacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Ubicaciones_EstanteriaId_Nivel_Posicion",
                table: "Ubicaciones");

            migrationBuilder.AddColumn<bool>(
                name: "CaraB",
                table: "Ubicaciones",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_EstanteriaId_Nivel_Posicion_CaraB",
                table: "Ubicaciones",
                columns: new[] { "EstanteriaId", "Nivel", "Posicion", "CaraB" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Ubicaciones_EstanteriaId_Nivel_Posicion_CaraB",
                table: "Ubicaciones");

            migrationBuilder.DropColumn(
                name: "CaraB",
                table: "Ubicaciones");

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_EstanteriaId_Nivel_Posicion",
                table: "Ubicaciones",
                columns: new[] { "EstanteriaId", "Nivel", "Posicion" },
                unique: true);
        }
    }
}
