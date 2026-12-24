using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class ClasificacionStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CategoriaLocal",
                table: "Articulos",
                type: "citext",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MarcaLocal",
                table: "Articulos",
                type: "citext",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CategoriaLocal",
                table: "Articulos");

            migrationBuilder.DropColumn(
                name: "MarcaLocal",
                table: "Articulos");
        }
    }
}
