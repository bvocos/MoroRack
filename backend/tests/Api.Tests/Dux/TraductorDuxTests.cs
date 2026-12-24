using System.Text.Json;
using Api.Features.Productos.Dux;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests.Dux;

/// <summary>La traducción del formato de Dux a nuestro modelo, con el formato documentado y con variantes razonables.</summary>
public class TraductorDuxTests
{
    private static readonly ContextoItemsDux Lista1Deposito1 = new(1, 1, ListaIncluyeIva: true);

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void Item_simple_con_el_formato_documentado()
    {
        var item = TraductorDux.Item(J("""
            {"cod_item":"PAL-BB-VTX","item":"Paleta Bullpadel Vertex","codigos_barra":["7791234567890"],"costo":180000.0,"porc_iva":21.0,
             "precios":[{"id":1,"nombre":"Lista general","precio":350000.0}],
             "stock":[{"id":1,"nombre":"Depósito central","stock_real":8.0,"stock_reservado":1.0,"stock_disponible":7.0}],
             "habilitado":true,"fecha_creacion":"2025-09-18"}
            """), Lista1Deposito1);

        Assert.Equal("PAL-BB-VTX", item.CodItem);
        Assert.Equal("Paleta Bullpadel Vertex", item.Nombre);
        Assert.True(item.Habilitado);
        Assert.Equal(21m, item.PorcIva);
        Assert.Equal(350000m, item.Precio);
        Assert.Equal(["7791234567890"], item.CodigosBarra);
        var detalle = Assert.Single(item.Detalles);
        Assert.Null(detalle.IdDetItem);
        Assert.Equal(7m, detalle.Stock);
        Assert.False(item.TieneTalleOColor);
        Assert.Empty(item.Problemas);
    }

    [Fact]
    public void Numeros_ids_y_booleanos_como_texto()
    {
        var item = TraductorDux.Item(J("""
            {"cod_item":12345,"item":"Pelota","porc_iva":"10.5","habilitado":"SI",
             "precios":[{"id":"1","precio":"1.234,56"}],
             "stock":[{"id":"1","stock_disponible":"3.0"}]}
            """), Lista1Deposito1);

        Assert.Equal("12345", item.CodItem);
        Assert.Equal(10.5m, item.PorcIva);
        Assert.Equal(1234.56m, item.Precio);
        Assert.Equal(3m, item.Detalles.Single().Stock);
        Assert.True(item.Habilitado);
        Assert.Empty(item.Problemas);
    }

    [Theory]
    [InlineData("800.0", 800.0)]
    [InlineData(" 1500 ", 1500)]
    [InlineData("1.234,56", 1234.56)]
    [InlineData("-2.5", -2.5)]
    [InlineData("1e3", 1000)]
    public void Numeros_de_texto(string texto, double esperado) =>
        Assert.Equal((decimal)esperado, TraductorDux.NumeroDeTexto(texto));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    public void Textos_que_no_son_numeros(string texto) => Assert.Null(TraductorDux.NumeroDeTexto(texto));

    [Fact]
    public void Campos_opcionales_ausentes_o_en_null()
    {
        var ausentes = TraductorDux.Item(J("""{"cod_item":"A","precios":[{"id":1,"precio":100}],"stock":[{"id":1,"stock_disponible":2}]}"""), Lista1Deposito1);
        var enNull = TraductorDux.Item(J("""
            {"cod_item":"A","item":null,"porc_iva":null,"codigos_barra":null,"habilitado":null,
             "precios":[{"id":1,"nombre":null,"precio":100}],
             "stock":[{"id":1,"stock_disponible":2,"id_det_item":null,"talle":null,"color":null,"cod_barra_detalle":null}]}
            """), Lista1Deposito1);

        foreach (var item in new[] { ausentes, enNull })
        {
            Assert.Equal("A", item.Nombre);
            Assert.True(item.Habilitado);
            Assert.Null(item.PorcIva);
            Assert.Empty(item.CodigosBarra);
            Assert.Equal(100m, item.Precio);
            Assert.Equal(2m, Assert.Single(item.Detalles).Stock);
            Assert.Empty(item.Problemas);
        }
    }

    [Fact]
    public void Habilitado_ausente_toma_el_valor_de_lo_pedido()
    {
        var item = TraductorDux.Item(J("""{"cod_item":"A"}"""), Lista1Deposito1 with { HabilitadoSiFalta = false });
        Assert.False(item.Habilitado);
    }

    [Fact]
    public void No_suma_depositos_virtuales_ni_filas_repetidas_de_la_variante()
    {
        var item=TraductorDux.Item(J("""
            {"cod_item":"A","stock":[
              {"id":1,"id_det_item":11,"stock_disponible":5},
              {"id":1,"id_det_item":11,"stock_disponible":5},
              {"id":2,"id_det_item":11,"stock_disponible":5},
              {"id":1,"id_det_item":12,"stock_disponible":4},
              {"id":1,"id_det_item":12,"stock_disponible":2}]}
            """), Lista1Deposito1);
        Assert.Equal(5m,item.Detalles.Single(d=>d.IdDetItem==11).Stock);
        Assert.Null(item.Detalles.Single(d=>d.IdDetItem==12).Stock);
    }

    [Fact]
    public void Precios_y_stock_de_otras_listas_y_depositos_mezclados()
    {
        var item = TraductorDux.Item(J("""
            {"cod_item":"A","porc_iva":21,
             "precios":[{"id":2,"precio":80},{"id":1,"precio":100},{"id":7,"precio":5}],
             "stock":[{"id":2,"stock_disponible":30},{"id":1,"stock_disponible":4},{"id":9,"stock_disponible":100}]}
            """), Lista1Deposito1);

        Assert.Equal(100m, item.Precio);
        Assert.Equal(4m, Assert.Single(item.Detalles).Stock);
    }

    [Fact]
    public void Sin_fila_del_deposito_el_stock_queda_sin_dato_y_sin_precio_de_la_lista_tambien()
    {
        var item = TraductorDux.Item(J("""{"cod_item":"A","precios":[{"id":2,"precio":80}],"stock":[{"id":2,"stock_disponible":30}]}"""), Lista1Deposito1);

        Assert.Null(item.Precio);
        Assert.Null(Assert.Single(item.Detalles).Stock);
        Assert.Contains(item.Problemas, p => p.Contains("No tiene precio en la lista 1"));
    }

    [Fact]
    public void Lista_sin_IVA_suma_el_IVA_del_item_y_sin_porc_iva_no_inventa_el_precio()
    {
        var sinIva = Lista1Deposito1 with { ListaIncluyeIva = false };
        var conIva = TraductorDux.Item(J("""{"cod_item":"A","porc_iva":21,"precios":[{"id":1,"precio":1000.01}],"stock":[]}"""), sinIva);
        var reducido = TraductorDux.Item(J("""{"cod_item":"B","porc_iva":10.5,"precios":[{"id":1,"precio":200}],"stock":[]}"""), sinIva);
        var sinPorcentaje = TraductorDux.Item(J("""{"cod_item":"C","precios":[{"id":1,"precio":1000}],"stock":[]}"""), sinIva);

        Assert.Equal(1000.01m, conIva.PrecioLista);
        Assert.Equal(1210.01m, conIva.Precio);
        Assert.Equal(221m, reducido.Precio);
        Assert.Null(sinPorcentaje.Precio);
        Assert.Contains(sinPorcentaje.Problemas, p => p.Contains("porc_iva"));
    }

    [Fact]
    public void Talles_y_colores_por_detalle_con_espacios_y_otra_caja()
    {
        var item = TraductorDux.Item(J("""
            {"cod_item":"REM","precios":[{"id":1,"precio":25000}],
             "stock":[
               {"id":1,"stock_disponible":2.75,"id_det_item":11,"talle":" m ","color":"NEGRO","cod_barra_detalle":"779001"},
               {"id":2,"stock_disponible":9,"id_det_item":11,"talle":" m ","color":"NEGRO"},
               {"id":1,"stock_disponible":-1,"id_det_item":12,"talle":"XL","color":"Azul   marino"},
               {"id":2,"stock_disponible":1,"id_det_item":13,"talle":"S","color":"Blanco"},
               {"id":1,"stock_disponible":5,"talle":"L","color":"Rojo"}
             ]}
            """), Lista1Deposito1);

        Assert.True(item.TieneTalleOColor);
        Assert.Collection(item.Detalles,
            d => { Assert.Equal(11, d.IdDetItem); Assert.Equal("m", d.Talle); Assert.Equal("NEGRO", d.Color); Assert.Equal(2.75m, d.Stock); Assert.Equal("779001", d.CodigoBarra); },
            d => { Assert.Equal(12, d.IdDetItem); Assert.Equal("Azul marino", d.Color); Assert.Equal(-1m, d.Stock); },
            // Existe en otro depósito pero no en el elegido: se conoce el detalle, sin dato de stock.
            d => { Assert.Equal(13, d.IdDetItem); Assert.Null(d.Stock); });
        Assert.Contains(item.Problemas, p => p.Contains("sin id_det_item"));
    }

    [Fact]
    public void Item_sin_cod_item_se_marca_como_problema()
    {
        var item = TraductorDux.Item(J("""{"cod_item":"  ","item":"Sin código"}"""), Lista1Deposito1);
        Assert.Equal("", item.CodItem);
        Assert.Contains(item.Problemas, p => p.Contains("cod_item"));
    }

    [Fact]
    public void Envoltorio_y_errores()
    {
        var cuerpo = J("""{"datos":[{"cod_item":"A"}],"paginacion":{"total":"60","offset":0,"limit":50,"hay_mas":"true"},"id_solicitud":"req_1"}""");
        Assert.Single(TraductorDux.Datos(cuerpo));
        Assert.True(TraductorDux.HayMas(cuerpo));
        Assert.Equal("req_1", TraductorDux.IdSolicitud(cuerpo));
        Assert.False(TraductorDux.HayMas(J("""{"datos":[]}""")));
        Assert.Empty(TraductorDux.Datos(J("""{"datos":null}""")));

        var error = TraductorDux.Error("""{"error":{"codigo":"LIMITE_PETICIONES_EXCEDIDO","mensaje":"Reintentá","reintentar_en_segundos":"2","id_solicitud":"req_9"}}""");
        Assert.Equal(("LIMITE_PETICIONES_EXCEDIDO", 2L, "req_9"), (error!.Codigo, error.ReintentarEnSegundos, error.IdSolicitud));
        Assert.Null(TraductorDux.Error("<html>Bad gateway</html>"));
    }

    [Fact]
    public void Configuracion_con_ids_como_texto_y_sin_nombres()
    {
        Assert.Equal(new DuxListaPrecio(2, 123, "Lista 2", false, true),
            TraductorDux.ListaPrecio(J("""{"id_lista_precio_venta":"2","id_empresa":123,"incluye_iva":"false"}""")));
        Assert.Equal(new DuxDeposito(1, null, "Central", false), TraductorDux.Deposito(J("""{"id_deposito":1,"deposito":"Central","habilitado":false}""")));
        Assert.Null(TraductorDux.Empresa(J("""{"razon_social":"Sin id"}""")));
    }

    /// <summary>De punta a punta (servidor falso → cliente → traductor): cualquier variante de formato da el mismo resultado.</summary>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, true, true)]
    public async Task Variantes_de_formato_del_servidor_falso(bool numerosComoTexto, bool omitirOpcionales, bool mezclar, bool camposExtra)
    {
        var dux = new ServidorDuxFalso();
        dux.Formato.NumerosComoTexto = numerosComoTexto;
        dux.Formato.OmitirOpcionalesVacios = omitirOpcionales;
        dux.Formato.MezclarListasYDepositos = mezclar;
        dux.Formato.CamposExtra = camposExtra;
        dux.Items.Add(ServidorDuxFalso.Item("PAL-1", 350000.5m, 7.9m, porcIva: null));
        dux.Items.Add(ServidorDuxFalso.ItemConDetalles("REM", 25000, (11, "M ", "negro", 2, "779001"), (12, "L", "Negro", -1, null)));
        var cliente = new DuxCliente(new HttpClient(dux) { BaseAddress = new Uri(DuxCliente.UrlBasePorDefecto) }, new EsperaRegistrada(),
            NullLogger<DuxCliente>.Instance);

        var items = (await cliente.Items(ServidorDuxFalso.TokenDePrueba, 2, 1, true, null, default)).Datos
            .Select(i => TraductorDux.Item(i, new ContextoItemsDux(2, 1, ListaIncluyeIva: true))).ToList();

        var paleta = items.Single(i => i.CodItem == "PAL-1");
        Assert.Equal(280000.40m, paleta.Precio);
        Assert.Null(paleta.PorcIva);
        Assert.Equal(7.9m, Assert.Single(paleta.Detalles).Stock);
        var remera = items.Single(i => i.CodItem == "REM");
        Assert.Equal(20000m, remera.Precio);
        Assert.Equal([(11L, "M", "negro", 2m), (12L, "L", "Negro", -1m)],
            remera.Detalles.Select(d => (d.IdDetItem!.Value, d.Talle, d.Color, d.Stock!.Value)));
        Assert.All(items, i => Assert.Empty(i.Problemas));
    }
}
