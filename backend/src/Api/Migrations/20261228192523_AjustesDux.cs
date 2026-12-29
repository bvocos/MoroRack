using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class AjustesDux : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ConfiguracionesAjustesDux",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Modo = table.Column<string>(type: "text", maxLength: 30, nullable: false),
                    IdSucursal = table.Column<long>(type: "bigint", nullable: true),
                    Sucursal = table.Column<string>(type: "text", nullable: true),
                    IdPersonal = table.Column<long>(type: "bigint", nullable: true),
                    Personal = table.Column<string>(type: "text", nullable: true),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModificadoPor = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfiguracionesAjustesDux", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConteosTotales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: false),
                    FechaHora = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: true),
                    Usuario = table.Column<string>(type: "text", nullable: false),
                    IdLectura = table.Column<Guid>(type: "uuid", nullable: false),
                    ContadoDeposito = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    ContadoLocal = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    StockDux = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    Pendiente = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    Diferencia = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    DetalleJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConteosTotales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConteosTotales_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AjustesDux",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConteoId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: false),
                    CodItem = table.Column<string>(type: "text", nullable: false),
                    IdDetItem = table.Column<long>(type: "bigint", nullable: true),
                    Diferencia = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    Estado = table.Column<string>(type: "text", maxLength: 30, nullable: false),
                    CodExterno = table.Column<string>(type: "text", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreadoPor = table.Column<string>(type: "text", nullable: false),
                    AprobadoPor = table.Column<string>(type: "text", nullable: true),
                    AprobadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Modo = table.Column<string>(type: "text", maxLength: 30, nullable: true),
                    EnviadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IdIngresoEgreso = table.Column<long>(type: "bigint", nullable: true),
                    Motivo = table.Column<string>(type: "text", nullable: true),
                    StockEsperado = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    StockVerificado = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AjustesDux", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AjustesDux_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AjustesDux_ConteosTotales_ConteoId",
                        column: x => x.ConteoId,
                        principalTable: "ConteosTotales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AjustesDux_ArticuloId",
                table: "AjustesDux",
                column: "ArticuloId");

            migrationBuilder.CreateIndex(
                name: "IX_AjustesDux_CodExterno",
                table: "AjustesDux",
                column: "CodExterno",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AjustesDux_ConteoId",
                table: "AjustesDux",
                column: "ConteoId");

            migrationBuilder.CreateIndex(
                name: "IX_AjustesDux_Estado",
                table: "AjustesDux",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_ConteosTotales_ArticuloId_FechaHora",
                table: "ConteosTotales",
                columns: new[] { "ArticuloId", "FechaHora" });

            migrationBuilder.CreateIndex(
                name: "IX_ConteosTotales_IdLectura",
                table: "ConteosTotales",
                column: "IdLectura",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AjustesDux");

            migrationBuilder.DropTable(
                name: "ConfiguracionesAjustesDux");

            migrationBuilder.DropTable(
                name: "ConteosTotales");
        }
    }
}
