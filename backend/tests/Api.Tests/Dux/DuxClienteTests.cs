using System.Net;
using Api.Features.Productos.Dux;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests.Dux;

/// <summary>Cliente de Dux contra el servidor falso: paginación, límite de pedidos, reintentos y errores.</summary>
public class DuxClienteTests
{
    private readonly ServidorDuxFalso dux = new();
    private readonly EsperaRegistrada espera = new();
    private const string Token = ServidorDuxFalso.TokenDePrueba;

    private DuxCliente Cliente() =>
        new(new HttpClient(dux) { BaseAddress = new Uri(DuxCliente.UrlBasePorDefecto) }, espera, NullLogger<DuxCliente>.Instance);

    private static string? Cod(System.Text.Json.JsonElement i) => i.GetProperty("cod_item").GetString();

    private void CargarItems(int cantidad)
    {
        for (var i = 1; i <= cantidad; i++) dux.Items.Add(ServidorDuxFalso.Item($"COD-{i:D3}", 1000 + i, i));
    }

    [Fact]
    public async Task Recorre_todas_las_paginas_de_a_50_con_el_token_y_junta_los_id_solicitud()
    {
        CargarItems(120);

        var r = await Cliente().Items(Token, 1, 1, habilitados: true, null, default);

        Assert.Equal(120, r.Datos.Count);
        Assert.Equal(120, r.Datos.Select(Cod).Distinct().Count());
        var pedidos = dux.PedidosA("v2/items").ToList();
        Assert.Equal([0, 50, 100], pedidos.Select(p => p.Offset));
        Assert.All(pedidos, p =>
        {
            Assert.Equal("50", p.Parametro("limit"));
            Assert.Equal("1", p.Parametro("id_lista_precio"));
            Assert.Equal("1", p.Parametro("id_deposito"));
            Assert.Equal("true", p.Parametro("habilitado"));
            Assert.Equal($"Bearer {Token}", p.Autorizacion);
        });
        Assert.Equal(3, r.IdsSolicitud.Distinct().Count());
    }

    [Fact]
    public async Task Pide_los_deshabilitados_y_los_actualizados_desde_una_fecha()
    {
        dux.Items.Add(ServidorDuxFalso.Item("VIEJO", 10, 1, habilitado: false));
        dux.Items.Add(ServidorDuxFalso.Item("NUEVO", 10, 1));
        dux.ActualizadoEl["NUEVO"] = new DateOnly(2026, 11, 10);

        var deshabilitados = await Cliente().Items(Token, 1, 1, habilitados: false, null, default);
        var recientes = await Cliente().Items(Token, 1, 1, habilitados: true, new DateOnly(2026, 11, 9), default);

        Assert.Equal(["VIEJO"], deshabilitados.Datos.Select(Cod));
        Assert.Equal(["NUEVO"], recientes.Datos.Select(Cod));
        Assert.Equal("2026-11-09", dux.PedidosA("v2/items").Last().Parametro("fecha_ult_actualizacion"));
    }

    [Fact]
    public async Task Devuelve_los_items_tal_cual_y_los_traduce_el_traductor()
    {
        dux.Items.Add(ServidorDuxFalso.ItemConDetalles("REMERA", 25000, (11, "M", "Negro", 2.75m, "779001"), (12, "L", "Negro", -1m, null)));

        var crudo = Assert.Single((await Cliente().Items(Token, 1, 1, true, null, default)).Datos);
        var item = TraductorDux.Item(crudo, new ContextoItemsDux(1, 1, ListaIncluyeIva: true));

        Assert.Equal(25000m, item.Precio);
        Assert.Collection(item.Detalles,
            d => { Assert.Equal(11, d.IdDetItem); Assert.Equal("M", d.Talle); Assert.Equal(2.75m, d.Stock); Assert.Equal("779001", d.CodigoBarra); },
            d => { Assert.Equal(12, d.IdDetItem); Assert.Equal(-1m, d.Stock); });
    }

    [Fact]
    public async Task Ante_un_429_espera_lo_que_indica_Retry_After_y_reintenta()
    {
        CargarItems(60);
        dux.Fallar(p => p.Ruta == "v2/items" && p.Offset == 50, _ => ServidorDuxFalso.Limite(retryAfter: 2), veces: 2);

        var r = await Cliente().Items(Token, 1, 1, true, null, default);

        Assert.Equal(60, r.Datos.Count);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)], espera.EsperasLargas);
        Assert.Equal([0, 50, 50, 50], dux.PedidosA("v2/items").Select(p => p.Offset));
    }

    [Fact]
    public async Task Sin_Retry_After_usa_reintentar_en_segundos_del_cuerpo()
    {
        dux.Fallar(p => p.Ruta == "v2/empresas", _ => ServidorDuxFalso.Limite(retryAfter: null, reintentarEnSegundos: 3), veces: 1);

        await Cliente().Empresas(Token, default);

        Assert.Equal([TimeSpan.FromSeconds(3)], espera.EsperasLargas);
    }

    [Fact]
    public async Task Si_el_limite_no_se_libera_corta_despues_del_tope_de_reintentos()
    {
        dux.Fallar(p => p.Ruta == "v2/empresas", _ => ServidorDuxFalso.Limite(retryAfter: 1));

        var ex = await Assert.ThrowsAsync<DuxException>(() => Cliente().Empresas(Token, default));

        Assert.Equal(TipoErrorDux.LimiteAgotado, ex.Tipo);
        Assert.Equal(DuxCliente.ReintentosPorLimite + 1, dux.PedidosA("v2/empresas").Count());
    }

    [Fact]
    public async Task Cuando_quedan_0_pedidos_espera_hasta_la_renovacion()
    {
        dux.Cupo = (0, DateTimeOffset.UtcNow.AddSeconds(3).ToUnixTimeSeconds());

        var cliente = Cliente();
        await cliente.Empresas(Token, default);
        await cliente.Depositos(Token, default);

        Assert.Contains(espera.EsperasLargas, e => e > TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task Un_token_rechazado_corta_enseguida_sin_reintentar()
    {
        var ex = await Assert.ThrowsAsync<DuxException>(() => Cliente().Empresas("otro-token-que-no-es-el-valido", default));

        Assert.Equal(TipoErrorDux.NoAutorizado, ex.Tipo);
        Assert.Single(dux.PedidosA("v2/empresas"));
    }

    [Fact]
    public async Task Un_error_500_pasajero_se_reintenta()
    {
        CargarItems(10);
        dux.Fallar(p => p.Ruta == "v2/items", _ => ServidorDuxFalso.Error(HttpStatusCode.InternalServerError, "ERROR_INTERNO", "Algo falló"), veces: 2);

        var r = await Cliente().Items(Token, 1, 1, true, null, default);

        Assert.Equal(10, r.Datos.Count);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], espera.EsperasLargas);
    }

    [Fact]
    public async Task Si_una_pagina_falla_a_mitad_de_la_lectura_no_devuelve_un_listado_parcial()
    {
        CargarItems(120);
        dux.Fallar(p => p.Ruta == "v2/items" && p.Offset == 100,
            _ => ServidorDuxFalso.Error(HttpStatusCode.InternalServerError, "ERROR_INTERNO", "Se cayó la base"));

        var ex = await Assert.ThrowsAsync<DuxException>(() => Cliente().Items(Token, 1, 1, true, null, default));

        Assert.Equal(TipoErrorDux.ErrorServidor, ex.Tipo);
        Assert.Contains("Se cayó la base", ex.Message);
        Assert.StartsWith("req_error_", ex.IdSolicitud);
        Assert.Equal(DuxCliente.ReintentosPorFalla + 1, dux.PedidosA("v2/items").Count(p => p.Offset == 100));
    }

    [Fact]
    public async Task Una_pagina_vacia_con_hay_mas_es_una_respuesta_invalida()
    {
        dux.Fallar(p => p.Ruta == "v2/depositos", _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"datos":[],"paginacion":{"total":10,"offset":0,"limit":50,"hay_mas":true},"id_solicitud":"req_x"}""")
        });

        var ex = await Assert.ThrowsAsync<DuxException>(() => Cliente().Depositos(Token, default));

        Assert.Equal(TipoErrorDux.RespuestaInvalida, ex.Tipo);
    }

    [Fact]
    public async Task Un_400_de_validacion_lleva_el_mensaje_de_Dux()
    {
        dux.Fallar(p => p.Ruta == "v2/sucursales",
            _ => ServidorDuxFalso.Error(HttpStatusCode.BadRequest, "VALIDACION", "id_empresa es obligatorio cuando hay más de una empresa"));

        var ex = await Assert.ThrowsAsync<DuxException>(() => Cliente().Sucursales(Token, null, default));

        Assert.Equal(TipoErrorDux.Validacion, ex.Tipo);
        Assert.Contains("id_empresa es obligatorio", ex.Message);
    }
}
