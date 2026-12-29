using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class FuncionPlanta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FuncionOperativa",
                table: "Plantas",
                type: "citext",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "NivelFisico",
                table: "Plantas",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.UpdateData(
                table: "Plantas",
                keyColumn: "Id",
                keyValue: new Guid("de905170-0000-0000-0000-000000000001"),
                columns: new[] { "FuncionOperativa", "NivelFisico" },
                values: new object[] { null, 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FuncionOperativa",
                table: "Plantas");

            migrationBuilder.DropColumn(
                name: "NivelFisico",
                table: "Plantas");
        }
    }
}
