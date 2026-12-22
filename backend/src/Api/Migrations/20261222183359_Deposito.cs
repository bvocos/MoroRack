using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class Deposito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CroquisImagenes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Tipo = table.Column<string>(type: "text", nullable: false),
                    Datos = table.Column<byte[]>(type: "bytea", nullable: false),
                    SubidaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CroquisImagenes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Planos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: false),
                    Largo = table.Column<double>(type: "double precision", nullable: false),
                    Alto = table.Column<double>(type: "double precision", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    CroquisTipo = table.Column<string>(type: "text", nullable: true),
                    CroquisAnchoPx = table.Column<int>(type: "integer", nullable: true),
                    CroquisAltoPx = table.Column<int>(type: "integer", nullable: true),
                    CroquisHuella = table.Column<string>(type: "text", nullable: true),
                    CroquisEscala = table.Column<double>(type: "double precision", nullable: false),
                    CroquisX = table.Column<double>(type: "double precision", nullable: false),
                    CroquisY = table.Column<double>(type: "double precision", nullable: false),
                    CroquisOpacidad = table.Column<double>(type: "double precision", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Planos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Sectores",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Color = table.Column<string>(type: "text", nullable: false),
                    X = table.Column<double>(type: "double precision", nullable: false),
                    Y = table.Column<double>(type: "double precision", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: false),
                    Largo = table.Column<double>(type: "double precision", nullable: false),
                    Rotacion = table.Column<double>(type: "double precision", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sectores", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Zonas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Nombre = table.Column<string>(type: "citext", nullable: false),
                    Codigo = table.Column<string>(type: "citext", nullable: false),
                    X = table.Column<double>(type: "double precision", nullable: false),
                    Y = table.Column<double>(type: "double precision", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: false),
                    Largo = table.Column<double>(type: "double precision", nullable: false),
                    Rotacion = table.Column<double>(type: "double precision", nullable: false),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Zonas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Estanterias",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Pasillo = table.Column<int>(type: "integer", nullable: false),
                    Numero = table.Column<int>(type: "integer", nullable: false),
                    X = table.Column<double>(type: "double precision", nullable: false),
                    Y = table.Column<double>(type: "double precision", nullable: false),
                    Rotacion = table.Column<double>(type: "double precision", nullable: false),
                    Ancho = table.Column<double>(type: "double precision", nullable: false),
                    Profundidad = table.Column<double>(type: "double precision", nullable: false),
                    Alto = table.Column<double>(type: "double precision", nullable: false),
                    Niveles = table.Column<int>(type: "integer", nullable: false),
                    PosicionesPorNivel = table.Column<int>(type: "integer", nullable: false),
                    SectorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Estanterias", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Estanterias_Sectores_SectorId",
                        column: x => x.SectorId,
                        principalTable: "Sectores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Ubicaciones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Codigo = table.Column<string>(type: "citext", nullable: false),
                    EstanteriaId = table.Column<Guid>(type: "uuid", nullable: true),
                    ZonaId = table.Column<Guid>(type: "uuid", nullable: true),
                    Nivel = table.Column<int>(type: "integer", nullable: true),
                    Posicion = table.Column<int>(type: "integer", nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    CodigoImpreso = table.Column<string>(type: "citext", nullable: true),
                    ImpresaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreadaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Ubicaciones", x => x.Id);
                    table.CheckConstraint("CK_Ubicaciones_EstanteriaOZona", "(\"EstanteriaId\" IS NULL) <> (\"ZonaId\" IS NULL)");
                    table.ForeignKey(
                        name: "FK_Ubicaciones_Estanterias_EstanteriaId",
                        column: x => x.EstanteriaId,
                        principalTable: "Estanterias",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Ubicaciones_Zonas_ZonaId",
                        column: x => x.ZonaId,
                        principalTable: "Zonas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Estanterias_SectorId",
                table: "Estanterias",
                column: "SectorId");

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_Codigo",
                table: "Ubicaciones",
                column: "Codigo",
                unique: true,
                filter: "\"Activa\"");

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_EstanteriaId_Nivel_Posicion",
                table: "Ubicaciones",
                columns: new[] { "EstanteriaId", "Nivel", "Posicion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Ubicaciones_ZonaId",
                table: "Ubicaciones",
                column: "ZonaId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CroquisImagenes");

            migrationBuilder.DropTable(
                name: "Planos");

            migrationBuilder.DropTable(
                name: "Ubicaciones");

            migrationBuilder.DropTable(
                name: "Estanterias");

            migrationBuilder.DropTable(
                name: "Zonas");

            migrationBuilder.DropTable(
                name: "Sectores");
        }
    }
}
