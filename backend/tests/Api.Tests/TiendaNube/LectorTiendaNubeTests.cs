using System.Text;
using System.Text.Json;
using Api.Features.Pedidos.TiendaNube;

namespace Api.Tests.TiendaNube;

public sealed class LectorTiendaNubeTests
{
    [Fact]
    public void Lee_el_pedido_y_del_comprador_solo_el_nombre()
    {
        var tn = new ServidorTiendaNubeFalso();
        var json = tn.Pedido(1001, new DateTimeOffset(2026, 12, 20, 15, 30, 0, TimeSpan.Zero), retiro: true,
            productos: [ServidorTiendaNubeFalso.Producto(1, "JO002", "Zapatilla", 2, valores: ["41,5", "Blanco"], cantidadComoTexto: true)]).ToJsonString();
        var p = LectorTiendaNube.Pedido(JsonDocument.Parse(json).RootElement)!;
        Assert.Equal((1001L, 1L, "Ana Compradora", true), (p.Id, p.Numero, p.Comprador, p.Retiro));
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 15, 30, 0, TimeSpan.Zero), p.ModificadoEn);
        Assert.True(p.Pagado);
        Assert.False(p.EmbaladoEnTienda);
        var l = Assert.Single(p.Lineas);
        Assert.Equal(("JO002", 2m), (l.Sku, l.Cantidad));
        Assert.Equal(["41,5", "Blanco"], l.Valores);
        // El registro no tiene dónde guardar correo, teléfono, dirección ni notas.
        Assert.DoesNotContain("ana@", JsonSerializer.Serialize(p));
        Assert.DoesNotContain("Calle Falsa", JsonSerializer.Serialize(p));
    }

    [Fact]
    public void Valores_localizados_o_en_el_nombre_y_kits()
    {
        const string json = """
            {"id": 7, "number": "107", "status": "open", "payment_status": "paid", "shipping_status": "unshipped", "created_at": "2026-12-01T10:00:00-0300",
             "products": [
               {"id": "1", "sku": "ULTRA102", "name": "Grip", "quantity": 1, "variant_values": [{"es": "Vainilla", "pt": "Baunilha"}]},
               {"id": 2, "sku": "JO002", "name": "Zapatilla Joma (41,5, Blanco)", "quantity": "1", "variant_values": []},
               {"id": 3, "sku": "KIT", "name": "Kit", "quantity": 1, "catalog_kit_id": 9}
             ]}
            """;
        var p = LectorTiendaNube.Pedido(JsonDocument.Parse(json).RootElement)!;
        Assert.Equal(107, p.Numero);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 13, 0, 0, TimeSpan.Zero), p.CreadoEn);
        Assert.True(p.EmbaladoEnTienda);
        Assert.False(p.DespachadoEnTienda);
        Assert.Equal(["Vainilla"], p.Lineas[0].Valores);
        Assert.Equal(["41,5", "Blanco"], p.Lineas[1].Valores);
        Assert.True(p.Lineas[2].Kit);
    }

    [Fact]
    public void La_firma_es_el_hmac_del_cuerpo_crudo_en_hexadecimal()
    {
        var cuerpo = Encoding.UTF8.GetBytes("""{"store_id":4242,"event":"order/paid","id":1001}""");
        var firma = FirmaTiendaNube.Calcular(cuerpo, "secreto");
        Assert.Matches("^[0-9a-f]{64}$", firma);
        Assert.True(FirmaTiendaNube.Valida(cuerpo, firma, "secreto"));
        Assert.True(FirmaTiendaNube.Valida(cuerpo, firma.ToUpperInvariant(), "secreto"));
        Assert.False(FirmaTiendaNube.Valida(cuerpo, firma, "otro-secreto"));
        Assert.False(FirmaTiendaNube.Valida(Encoding.UTF8.GetBytes("""{"store_id":4242,"event":"order/paid","id":1002}"""), firma, "secreto"));
        Assert.False(FirmaTiendaNube.Valida(cuerpo, null, "secreto"));
        Assert.False(FirmaTiendaNube.Valida(cuerpo, "no-es-hex", "secreto"));
        Assert.False(FirmaTiendaNube.Valida(cuerpo, Convert.ToBase64String(Convert.FromHexString(firma)), "secreto"));
    }
}
