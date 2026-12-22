using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class ProductosDux : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Articulos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Codigo = table.Column<string>(type: "text", nullable: false),
                    IdDetalle = table.Column<long>(type: "bigint", nullable: true),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Talle = table.Column<string>(type: "citext", nullable: true),
                    Color = table.Column<string>(type: "citext", nullable: true),
                    CodigosBarra = table.Column<List<string>>(type: "text[]", nullable: false),
                    Stock = table.Column<decimal>(type: "numeric", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false),
                    Busqueda = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Articulos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConexionesDux",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenCifrado = table.Column<string>(type: "text", nullable: true),
                    TokenUltimos4 = table.Column<string>(type: "text", nullable: true),
                    IdDeposito = table.Column<long>(type: "bigint", nullable: true),
                    Deposito = table.Column<string>(type: "citext", nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    FrecuenciaMinutos = table.Column<int>(type: "integer", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConexionesDux", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SincronizacionesDux",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Inicio = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Fin = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Origen = table.Column<string>(type: "citext", nullable: false),
                    Leidos = table.Column<int>(type: "integer", nullable: false),
                    Nuevos = table.Column<int>(type: "integer", nullable: false),
                    Cambiados = table.Column<int>(type: "integer", nullable: false),
                    DadosDeBaja = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "citext", nullable: true),
                    PideConfirmacion = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SincronizacionesDux", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Articulos_Codigo_IdDetalle",
                table: "Articulos",
                columns: new[] { "Codigo", "IdDetalle" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_SincronizacionesDux_Inicio",
                table: "SincronizacionesDux",
                column: "Inicio");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Articulos");

            migrationBuilder.DropTable(
                name: "ConexionesDux");

            migrationBuilder.DropTable(
                name: "SincronizacionesDux");
        }
    }
}
