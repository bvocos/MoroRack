using Api.Features.Pedidos;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;

namespace Api.Tests.TiendaNube;

/// <summary>Los casos del pedido: JO002 en tres talles, ULTRA102 en dos colores, BP1027 y BP1028 con un SKU por talle.</summary>
public sealed class EmparejadorTests
{
    private static Articulo A(string codigo, string? talle = null, string? color = null, bool activo = true) =>
        new() { Codigo = codigo, Talle = talle, Color = color, Activo = activo, Nombre = codigo };

    private static readonly Articulo Jo415 = A("JO002", "41.5", "Blanco"), Jo42 = A("JO002", "42", "Blanco"), Jo45 = A("JO002", "45", "Blanco");
    private static readonly Articulo Choco = A("ULTRA102", color: "Chocolate"), Vaini = A("ULTRA102", color: "Vainilla");
    private static readonly Articulo Bp1027 = A("BP1027", "1"), Bp1028 = A("BP1028", "2");

    private static LineaLeida L(string? sku, params string[] valores) => new(1, 10, 100, sku, "Producto", valores, 1, false);

    [Theory]
    [InlineData("41,5")]
    [InlineData("41.5")]
    [InlineData("Talle 41,50")]
    [InlineData(" 41.5 ")]
    public void El_talle_se_compara_con_coma_o_punto(string talle)
    {
        var e = Emparejador.Emparejar(L("JO002", talle, "Blanco"), [Jo415, Jo42, Jo45], null);
        Assert.Equal((EstadoLinea.Emparejada, Jo415.Id, ComoSeEmparejo.Variante), (e.Estado, e.ArticuloId, e.Como));
    }

    [Fact]
    public void Sin_el_color_alcanza_con_el_talle()
    {
        Assert.Equal(Jo42.Id, Emparejador.Emparejar(L("JO002", "42"), [Jo415, Jo42, Jo45], null).ArticuloId);
        Assert.Equal(Jo45.Id, Emparejador.Emparejar(L("JO002", "45"), [Jo415, Jo42, Jo45], null).ArticuloId);
    }

    [Theory]
    [InlineData("chocolate", "Chocolate")]
    [InlineData("VAINILLA", "Vainilla")]
    [InlineData("Vainílla", "Vainilla")]
    public void El_color_sin_distinguir_mayusculas_ni_acentos(string valor, string esperado)
    {
        var e = Emparejador.Emparejar(L("ULTRA102", valor), [Choco, Vaini], null);
        Assert.Equal(esperado == "Chocolate" ? Choco.Id : Vaini.Id, e.ArticuloId);
    }

    [Fact]
    public void Un_sku_por_talle_se_empareja_por_codigo()
    {
        var e = Emparejador.Emparejar(L("BP1027", "1"), [Bp1027], null);
        Assert.Equal((EstadoLinea.Emparejada, Bp1027.Id, ComoSeEmparejo.Codigo), (e.Estado, e.ArticuloId, e.Como));
        Assert.Equal(Bp1028.Id, Emparejador.Emparejar(L("BP1028"), [Bp1028], null).ArticuloId);
    }

    [Fact]
    public void Ambiguo_o_sin_articulo_queda_sin_emparejar()
    {
        var sinVariante = Emparejador.Emparejar(L("JO002"), [Jo415, Jo42, Jo45], null);
        Assert.Equal(EstadoLinea.SinEmparejar, sinVariante.Estado);
        Assert.Contains("3 variantes", sinVariante.Motivo);
        Assert.DoesNotContain("JO002", sinVariante.Motivo);
        Assert.Equal(EstadoLinea.SinEmparejar, Emparejador.Emparejar(L("JO002", "43"), [Jo415, Jo42, Jo45], null).Estado);
        Assert.Equal("No se encontró ese producto en Dux.", Emparejador.Emparejar(L("NOEXISTE"), [], null).Motivo);
        Assert.Equal("Tienda Nube no dice qué producto de Dux es.", Emparejador.Emparejar(L(null), [], null).Motivo);
        Assert.Contains("deshabilitado", Emparejador.Emparejar(L("VIEJO"), [A("VIEJO", activo: false)], null).Motivo);
    }

    [Fact]
    public void Lo_elegido_por_variante_gana_y_los_kits_van_a_mano()
    {
        var elegido = Guid.NewGuid();
        Assert.Equal((EstadoLinea.Emparejada, elegido, ComoSeEmparejo.Elegido),
            (Emparejador.Emparejar(L("JO002"), [Jo415, Jo42], elegido) is var e ? (e.Estado, e.ArticuloId, e.Como) : default));
        var kit = Emparejador.Emparejar(L("KIT1") with { Kit = true }, [A("KIT1")], null);
        Assert.Equal(EstadoLinea.Kit, kit.Estado);
        Assert.Contains("revisalo a mano", kit.Motivo);
    }
}
