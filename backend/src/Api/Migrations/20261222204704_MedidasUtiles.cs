using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class MedidasUtiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "AlturaUtilCm",
                table: "Estanterias",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "AnchoUtilCm",
                table: "Estanterias",
                type: "double precision",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlturaUtilCm",
                table: "Estanterias");

            migrationBuilder.DropColumn(
                name: "AnchoUtilCm",
                table: "Estanterias");
        }
    }
}
