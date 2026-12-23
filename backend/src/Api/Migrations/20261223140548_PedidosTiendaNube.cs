using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Migrations
{
    /// <inheritdoc />
    public partial class PedidosTiendaNube : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LineaPedidoId",
                table: "Movimientos",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AvisosTiendaNube",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Evento = table.Column<string>(type: "text", maxLength: 100, nullable: false),
                    IdRecurso = table.Column<long>(type: "bigint", nullable: true),
                    RecibidoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProcesadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Intentos = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    PedidosJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AvisosTiendaNube", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ConexionesTiendaNube",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IdAplicacion = table.Column<string>(type: "text", nullable: true),
                    SecretoCifrado = table.Column<string>(type: "text", nullable: true),
                    SecretoUltimos4 = table.Column<string>(type: "text", nullable: true),
                    TokenCifrado = table.Column<string>(type: "text", nullable: true),
                    TokenUltimos4 = table.Column<string>(type: "text", nullable: true),
                    IdTienda = table.Column<long>(type: "bigint", nullable: true),
                    Alcances = table.Column<string>(type: "text", nullable: true),
                    ConectadaEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Activa = table.Column<bool>(type: "boolean", nullable: false),
                    CreadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ModificadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConexionesTiendaNube", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DiagnosticosTiendaNube",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    FechaHora = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Usuario = table.Column<string>(type: "citext", nullable: false),
                    ResultadoJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiagnosticosTiendaNube", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EleccionesVariante",
                columns: table => new
                {
                    IdVariante = table.Column<long>(type: "bigint", nullable: false),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: false),
                    Usuario = table.Column<string>(type: "text", nullable: false),
                    FechaHora = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EleccionesVariante", x => x.IdVariante);
                    table.ForeignKey(
                        name: "FK_EleccionesVariante_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EstadosAutorizacion",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Huella = table.Column<string>(type: "text", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sello = table.Column<string>(type: "text", nullable: false),
                    HuellaNavegador = table.Column<string>(type: "text", nullable: false),
                    VenceEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EstadosAutorizacion", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Pedidos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IdTiendaNube = table.Column<long>(type: "bigint", nullable: false),
                    Numero = table.Column<long>(type: "bigint", nullable: false),
                    Comprador = table.Column<string>(type: "text", maxLength: 200, nullable: true),
                    CreadoEnTienda = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PagadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModificadoEnTienda = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EstadoTienda = table.Column<string>(type: "text", nullable: false),
                    PagoTienda = table.Column<string>(type: "text", nullable: false),
                    EnvioTienda = table.Column<string>(type: "text", nullable: true),
                    Retiro = table.Column<bool>(type: "boolean", nullable: false),
                    IngresoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Cancelado = table.Column<bool>(type: "boolean", nullable: false),
                    SalioSinRegistrar = table.Column<bool>(type: "boolean", nullable: false),
                    ArmandoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ArmandoPor = table.Column<string>(type: "text", nullable: true),
                    ArmandoDesde = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArmadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ArmadoPor = table.Column<string>(type: "text", nullable: true),
                    ArmadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ControladoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ControladoPor = table.Column<string>(type: "text", nullable: true),
                    ControladoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ControloQuienArmo = table.Column<bool>(type: "boolean", nullable: false),
                    DespachadoPor = table.Column<string>(type: "text", nullable: true),
                    DespachadoEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pedidos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RevisionesTiendaNube",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CargaInicialEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ModificadosDesde = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UltimaRevisionEn = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    UltimoError = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RevisionesTiendaNube", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LineasPedido",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PedidoId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdTiendaNube = table.Column<long>(type: "bigint", nullable: false),
                    IdProducto = table.Column<long>(type: "bigint", nullable: true),
                    IdVariante = table.Column<long>(type: "bigint", nullable: true),
                    Sku = table.Column<string>(type: "text", nullable: true),
                    Nombre = table.Column<string>(type: "text", nullable: false),
                    Variante = table.Column<string>(type: "text", nullable: true),
                    Cantidad = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    Vigente = table.Column<bool>(type: "boolean", nullable: false),
                    Estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Como = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    ArticuloId = table.Column<Guid>(type: "uuid", nullable: true),
                    Motivo = table.Column<string>(type: "text", nullable: true),
                    Controlado = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineasPedido", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LineasPedido_Articulos_ArticuloId",
                        column: x => x.ArticuloId,
                        principalTable: "Articulos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasPedido_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalTable: "Pedidos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Movimientos_LineaPedidoId",
                table: "Movimientos",
                column: "LineaPedidoId");

            migrationBuilder.CreateIndex(
                name: "IX_AvisosTiendaNube_ProcesadoEn",
                table: "AvisosTiendaNube",
                column: "ProcesadoEn");

            migrationBuilder.CreateIndex(
                name: "IX_EleccionesVariante_ArticuloId",
                table: "EleccionesVariante",
                column: "ArticuloId");

            migrationBuilder.CreateIndex(
                name: "IX_EstadosAutorizacion_Huella",
                table: "EstadosAutorizacion",
                column: "Huella",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineasPedido_ArticuloId",
                table: "LineasPedido",
                column: "ArticuloId");

            migrationBuilder.CreateIndex(
                name: "IX_LineasPedido_PedidoId_IdTiendaNube",
                table: "LineasPedido",
                columns: new[] { "PedidoId", "IdTiendaNube" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_Estado",
                table: "Pedidos",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_IdTiendaNube",
                table: "Pedidos",
                column: "IdTiendaNube",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Movimientos_LineasPedido_LineaPedidoId",
                table: "Movimientos",
                column: "LineaPedidoId",
                principalTable: "LineasPedido",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Movimientos_LineasPedido_LineaPedidoId",
                table: "Movimientos");

            migrationBuilder.DropTable(
                name: "AvisosTiendaNube");

            migrationBuilder.DropTable(
                name: "ConexionesTiendaNube");

            migrationBuilder.DropTable(
                name: "DiagnosticosTiendaNube");

            migrationBuilder.DropTable(
                name: "EleccionesVariante");

            migrationBuilder.DropTable(
                name: "EstadosAutorizacion");

            migrationBuilder.DropTable(
                name: "LineasPedido");

            migrationBuilder.DropTable(
                name: "RevisionesTiendaNube");

            migrationBuilder.DropTable(
                name: "Pedidos");

            migrationBuilder.DropIndex(
                name: "IX_Movimientos_LineaPedidoId",
                table: "Movimientos");

            migrationBuilder.DropColumn(
                name: "LineaPedidoId",
                table: "Movimientos");
        }
    }
}
