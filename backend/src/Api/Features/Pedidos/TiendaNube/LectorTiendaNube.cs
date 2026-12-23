using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Api.Features.Pedidos.TiendaNube;

/// <summary>Un producto de un pedido, como lo manda Tienda Nube.</summary>
public sealed record LineaLeida(long Id, long? IdProducto, long? IdVariante, string? Sku, string Nombre, IReadOnlyList<string> Valores, decimal Cantidad, bool Kit);

/// <summary>Un pedido, sólo con lo que hace falta para prepararlo. Del comprador, sólo el nombre.</summary>
public sealed record PedidoLeido(long Id, long Numero, string? Comprador, DateTimeOffset CreadoEn, DateTimeOffset? PagadoEn, DateTimeOffset ModificadoEn,
    string Estado, string Pago, string? Envio, bool Retiro, IReadOnlyList<LineaLeida> Lineas)
{
    public bool Pagado => Pago == "paid";
    /// <summary>Cancelado, o con el pago devuelto o anulado: no hay que mandar nada.</summary>
    public bool Anulado => Estado == "cancelled" || Pago is "refunded" or "voided";
    /// <summary>
    /// Tienda Nube ya lo tiene embalado o despachado. <c>unpacked</c> es «sin embalar»; <c>unshipped</c>, embalado sin
    /// despachar; <c>shipped</c> y <c>delivered</c>, despachado. Sin dato, se toma como sin embalar.
    /// </summary>
    public bool EmbaladoEnTienda => Envio is { Length: > 0 } e && e != "unpacked";
    public bool DespachadoEnTienda => Envio is "shipped" or "delivered";
}

/// <summary>Lee el JSON de Tienda Nube con tolerancia: los números pueden venir como texto y las fechas sin «:» en la zona.</summary>
public static class LectorTiendaNube
{
    public const int LargoComprador = 200;

    public static PedidoLeido? Pedido(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Object || Numero(p, "id") is not { } id) return null;
        var lineas = new List<LineaLeida>();
        if (p.TryGetProperty("products", out var productos) && productos.ValueKind == JsonValueKind.Array)
            foreach (var l in productos.EnumerateArray())
                if (Linea(l) is { } linea) lineas.Add(linea);
        var comprador = (p.TryGetProperty("customer", out var c) && c.ValueKind == JsonValueKind.Object ? Texto(c, "name") : null)
            ?? Texto(p, "contact_name") ?? Texto(p, "billing_name");
        comprador = comprador?.Trim() is { Length: > 0 } n ? (n.Length > LargoComprador ? n[..LargoComprador] : n) : null;
        var creado = Fecha(p, "created_at") ?? DateTimeOffset.UtcNow;
        return new PedidoLeido(id, Numero(p, "number") ?? id, comprador, creado, Fecha(p, "paid_at"), Fecha(p, "updated_at") ?? creado,
            Texto(p, "status") ?? "", Texto(p, "payment_status") ?? "", Texto(p, "shipping_status"),
            Texto(p, "shipping_pickup_type") == "pickup", lineas);
    }

    private static LineaLeida? Linea(JsonElement l)
    {
        if (l.ValueKind != JsonValueKind.Object || Numero(l, "id") is not { } id) return null;
        var valores = new List<string>();
        if (l.TryGetProperty("variant_values", out var vv) && vv.ValueKind == JsonValueKind.Array)
            foreach (var v in vv.EnumerateArray())
                if (Localizado(v) is { Length: > 0 } t) valores.Add(t.Trim());
        var nombre = Texto(l, "name")?.Trim() ?? "";
        // Sin valores sueltos, Tienda Nube suele ponerlos en el nombre: «Zapatilla Joma (41.5, Blanco)». Coma y espacio: «41,5» es un talle.
        if (valores.Count == 0 && nombre.EndsWith(')') && nombre.LastIndexOf('(') is var abre and > 0)
            valores.AddRange(nombre[(abre + 1)..^1].Split(", ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var kit = l.TryGetProperty("kit", out var k) && k.ValueKind == JsonValueKind.True
            || Numero(l, "catalog_kit_id") is not null || Numero(l, "order_kit_id") is not null;
        return new LineaLeida(id, Numero(l, "product_id"), Numero(l, "variant_id"), Texto(l, "sku")?.Trim() is { Length: > 0 } s ? s : null, nombre,
            valores, Decimal(l, "quantity") ?? 0, kit);
    }

    /// <summary>Un texto, o un objeto con el texto por idioma (<c>{"es": "41.5"}</c>): primero el español.</summary>
    private static string? Localizado(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        JsonValueKind.Object => (v.TryGetProperty("es", out var es) && es.ValueKind == JsonValueKind.String ? es.GetString() : null)
            ?? v.EnumerateObject().Select(p => p.Value).FirstOrDefault(x => x.ValueKind == JsonValueKind.String).GetString(),
        _ => null,
    };

    public static string? Texto(JsonElement e, string nombre) => e.TryGetProperty(nombre, out var v) ? v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.GetRawText(),
        _ => null,
    } : null;

    public static long? Numero(JsonElement e, string nombre) => e.TryGetProperty(nombre, out var v) ? v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetInt64(out var n) => n,
        JsonValueKind.String when long.TryParse(v.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    } : null;

    public static decimal? Decimal(JsonElement e, string nombre) => e.TryGetProperty(nombre, out var v) ? v.ValueKind switch
    {
        JsonValueKind.Number when v.TryGetDecimal(out var n) => n,
        JsonValueKind.String when decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    } : null;

    /// <summary>ISO 8601; Tienda Nube escribe la zona como «+0000».</summary>
    public static DateTimeOffset? Fecha(JsonElement e, string nombre)
    {
        if (Texto(e, nombre) is not { Length: > 0 } t) return null;
        if (DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var f)) return f.ToUniversalTime();
        if (t.Length > 5 && t[^5] is '+' or '-' && DateTimeOffset.TryParse($"{t[..^2]}:{t[^2..]}", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out f))
            return f.ToUniversalTime();
        return null;
    }
}

/// <summary>La firma de los webhooks: HMAC-SHA256 del cuerpo tal cual llegó, con el «Client Secret», en hexadecimal.</summary>
public static class FirmaTiendaNube
{
    public const string Encabezado = "x-linkedstore-hmac-sha256";

    public static string Calcular(ReadOnlySpan<byte> cuerpo, string secreto) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), cuerpo));

    /// <summary>Compara en tiempo constante. Sin firma, o con una que no es hexadecimal, no vale.</summary>
    public static bool Valida(ReadOnlySpan<byte> cuerpo, string? firma, string secreto)
    {
        if (string.IsNullOrWhiteSpace(firma) || string.IsNullOrEmpty(secreto)) return false;
        byte[] recibida;
        try { recibida = Convert.FromHexString(firma.Trim()); }
        catch (FormatException) { return false; }
        return CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secreto), cuerpo), recibida);
    }
}
