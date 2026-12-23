using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class StockPorUbicacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NoSeGuarda",
                table: "Articulos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "UbicacionFijaId",
                table: "Articulos",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Movimientos",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FechaHora = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: true),
                    Usuario = table.Column<string>(type: "text", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: false),
                    Cantidad = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    DesdeId = table.Column<Guid>(type: "uuid", nullable: true),
                    HaciaId = table.Column<Guid>(type: "uuid", nullable: true),
                    Motivo = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Nota = table.Column<string>(type: "text", maxLength: 200, nullable: true),
                    DeshaceId = table.Column<long>(type: "bigint", nullable: true),
                    OtroArticuloEnLaGaveta = table.Column<bool>(type: "boolean", nullable: false),
                    IdLectura = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Movimientos", x => x.Id);
                    table.CheckConstraint("CK_Movimientos_CantidadPositiva", "\"Cantidad\" > 0");
                    table.CheckConstraint("CK_Movimientos_DesdeOHacia", "\"DesdeId\" IS NOT NULL OR \"HaciaId\" IS NOT NULL");
                    table.CheckConstraint("CK_Movimientos_DistintoLugar", "\"DesdeId\" IS DISTINCT FROM \"HaciaId\"");
                    table.ForeignKey(
                        name: "FK_Movimientos_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimientos_Movimientos_DeshaceId",
                        column: x => x.DeshaceId,
                        principalTable: "Movimientos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimientos_Ubicaciones_DesdeId",
                        column: x => x.DesdeId,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimientos_Ubicaciones_HaciaId",
                        column: x => x.HaciaId,
                        principalTable: "Ubicaciones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Movimientos_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Articulos_UbicacionFijaId",
                table: "Articulos",
                column: "UbicacionFijaId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_ArticuloId",
                table: "Movimientos",
                column: "ArticuloId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_DesdeId",
                table: "Movimientos",
                column: "DesdeId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_DeshaceId",
                table: "Movimientos",
                column: "DeshaceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_FechaHora",
                table: "Movimientos",
                column: "FechaHora");

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_HaciaId",
                table: "Movimientos",
                column: "HaciaId");

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_IdLectura",
                table: "Movimientos",
                column: "IdLectura",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_UsuarioId_FechaHora",
                table: "Movimientos",
                columns: new[] { "UsuarioId", "FechaHora" });

            migrationBuilder.AddForeignKey(
                name: "FK_Articulos_Ubicaciones_UbicacionFijaId",
                table: "Articulos",
                column: "UbicacionFijaId",
                principalTable: "Ubicaciones",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
            // Un movimiento no se edita ni se borra, tampoco por error desde otro programa: se corrige con otro movimiento.
            migrationBuilder.Sql("""
                CREATE FUNCTION movimientos_no_se_cambian() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'Los movimientos no se editan ni se borran: se corrigen con otro movimiento.';
                END $$;
                CREATE TRIGGER movimientos_no_se_cambian BEFORE UPDATE OR DELETE ON "Movimientos"
                    FOR EACH ROW EXECUTE FUNCTION movimientos_no_se_cambian();
                CREATE TRIGGER movimientos_no_se_vacian BEFORE TRUNCATE ON "Movimientos"
                    FOR EACH STATEMENT EXECUTE FUNCTION movimientos_no_se_cambian();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER movimientos_no_se_vacian ON "Movimientos";
                DROP TRIGGER movimientos_no_se_cambian ON "Movimientos";
                DROP FUNCTION movimientos_no_se_cambian();
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Articulos_Ubicaciones_UbicacionFijaId",
                table: "Articulos");

            migrationBuilder.DropTable(
                name: "Movimientos");

            migrationBuilder.DropIndex(
                name: "IX_Articulos_UbicacionFijaId",
                table: "Articulos");

            migrationBuilder.DropColumn(
                name: "NoSeGuarda",
                table: "Articulos");

            migrationBuilder.DropColumn(
                name: "UbicacionFijaId",
                table: "Articulos");
        }
    }
}
