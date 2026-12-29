using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Api.Tests.TiendaNube;

/// <summary>Un pedido que recibió la Tienda Nube falsa, con los encabezados que importan.</summary>
internal sealed record PedidoTn(HttpMethod Metodo, string Ruta, Dictionary<string, string> Consulta, string? Token, string? UserAgent, string? Cuerpo);

/// <summary>
/// Tienda Nube falsa en memoria (ninguna prueba usa la tienda real ni un token real). Responde como la API 2025-03
/// documentada: <c>/{tienda}/orders</c> con filtros y páginas de hasta 200 (404 pasada la última), <c>/{tienda}/orders/{id}</c>,
/// <c>/{tienda}/webhooks</c>, y el canje del código en <c>/apps/authorize/token</c>. Exige el token y el User-Agent.
/// </summary>
internal sealed class ServidorTiendaNubeFalso : HttpMessageHandler
{
    public const long Tienda = 4242;
    public const string TokenDePrueba = "token-tn-falso-de-pruebas-0000-wxyz";
    public const string IdAplicacion = "9001";
    public const string SecretoDePrueba = "secreto-tn-falso-de-pruebas-1234";
    public const string NombreTienda = "Empire de pruebas";
    /// <summary>Tokens de «aplicaciones a medida» inventados: dos de esta tienda, uno sin el permiso de productos y uno de otra tienda.</summary>
    public const string TokenAMedida = "token-a-medida-falso-0000-aaaa";
    public const string TokenAMedidaNuevo = "token-a-medida-falso-0000-bbbb";
    public const string TokenSinProductos = "token-a-medida-falso-0000-cccc";
    public const string TokenOtraTienda = "token-a-medida-falso-0000-dddd";
    public const long OtraTienda = 5353;

    private readonly object cerrojo = new();
    private readonly List<(Func<PedidoTn, bool> Cuando, Func<HttpResponseMessage> Respuesta, int Veces)> fallas = [];
    private long webhooks;

    public Dictionary<long, JsonObject> Pedidos { get; } = [];
    /// <summary>Productos con sus fotos (<c>images</c>) y variantes (<c>image_id</c>), para <c>/products?ids=</c>.</summary>
    public Dictionary<long, JsonObject> Productos { get; } = [];
    public List<PedidoTn> Recibidos { get; } = [];
    public List<JsonObject> Webhooks { get; } = [];
    /// <summary>Códigos de autorización válidos (de un solo uso, como los reales).</summary>
    public HashSet<string> Codigos { get; } = [];
    public string Alcances { get; set; } = "read_orders,read_products";
    /// <summary>Los tokens que acepta: de qué tienda son y qué permisos tienen (el de OAuth, los de <see cref="Alcances"/>). Se pueden revocar.</summary>
    public Dictionary<string, (long Tienda, string? Alcances)> Tokens { get; } = new()
    {
        [TokenDePrueba] = (Tienda, null), [TokenAMedida] = (Tienda, "read_orders,read_products"), [TokenAMedidaNuevo] = (Tienda, "read_orders,read_products"),
        [TokenSinProductos] = (Tienda, "read_orders"), [TokenOtraTienda] = (OtraTienda, "read_orders,read_products"),
    };
    /// <summary>Como una aplicación del portal con una lista de IP permitidas que no incluye a MoroRack: 403 a todo.</summary>
    public string? IpBloqueada { get; set; }

    public void Fallar(Func<PedidoTn, bool> cuando, Func<HttpResponseMessage> respuesta, int veces = 1)
    {
        lock (cerrojo) fallas.Add((cuando, respuesta, veces));
    }

    public static HttpResponseMessage Limite(int resetMs)
    {
        var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{\"code\":429}") };
        r.Headers.Add("x-rate-limit-limit", "40");
        r.Headers.Add("x-rate-limit-remaining", "0");
        r.Headers.Add("x-rate-limit-reset", resetMs.ToString(CultureInfo.InvariantCulture));
        return r;
    }

    // ——— Pedidos con la forma documentada ———

    public static JsonObject Producto(long id, string? sku, string nombre, decimal cantidad, long? variante = null, string[]? valores = null, bool kit = false,
        bool cantidadComoTexto = false) => new()
    {
        ["id"] = id, ["product_id"] = id * 10, ["variant_id"] = variante ?? id * 100, ["name"] = nombre, ["sku"] = sku, ["price"] = "1000.00",
        ["quantity"] = cantidadComoTexto ? JsonValue.Create(cantidad.ToString(CultureInfo.InvariantCulture)) : JsonValue.Create(cantidad),
        ["variant_values"] = new JsonArray((valores ?? []).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
        ["catalog_kit_id"] = kit ? 77 : null, ["order_kit_id"] = null, ["barcode"] = null,
    };

    /// <summary>Un pedido como lo manda Tienda Nube: con datos del comprador que MoroRack no tiene que guardar.</summary>
    /// <param name="entrega">
    /// <c>local</c> (retiro en el local «Empire Padel», transportista <c>locale</c>), <c>sucursal</c> (el «Punto de retiro» del
    /// correo: también <c>pickup</c>, pero de un transportista) o <c>domicilio</c>. Sin dato, según <paramref name="retiro"/>.
    /// </param>
    /// <param name="conDespachos">Sin órdenes de despacho, sólo con los campos del pedido.</param>
    public JsonObject Pedido(long id, DateTimeOffset modificado, string pago = "paid", string envio = "unpacked", string estado = "open", bool retiro = false,
        string? entrega = null, bool conDespachos = true, params JsonObject[] productos)
    {
        entrega ??= retiro ? "local" : "domicilio";
        var (tipo, transportista, opcion) = entrega switch
        {
            "local" => ("pickup", "locale", "Empire Padel"),
            "sucursal" => ("pickup", "api", "Punto de retiro"),
            _ => ("ship", "api", "Correo Argentino a domicilio"),
        };
        var p = new JsonObject
        {
            ["id"] = id, ["number"] = id - 1000, ["token"] = "tok", ["store_id"] = Tienda,
            ["contact_name"] = "Ana Compradora", ["contact_email"] = "ana@ejemplo.com", ["contact_phone"] = "+54 11 5555-0000",
            ["contact_identification"] = "20123456789", ["note"] = "Tocar timbre 3B",
            ["customer"] = new JsonObject { ["id"] = 55, ["name"] = "Ana Compradora", ["email"] = "ana@ejemplo.com", ["phone"] = "+54 11 5555-0000" },
            ["shipping_address"] = new JsonObject { ["name"] = "Ana Compradora", ["address"] = "Calle Falsa", ["number"] = "123", ["city"] = "Rosario" },
            ["status"] = estado, ["payment_status"] = pago, ["shipping_status"] = envio,
            ["shipping_pickup_type"] = tipo, ["shipping"] = transportista == "locale" ? "branch" : "api", ["shipping_option"] = opcion,
            ["shipping_store_branch_name"] = transportista == "locale" ? opcion : null,
            ["fulfillments"] = conDespachos ? new JsonArray(new JsonObject
            {
                ["id"] = $"01FO{id}", ["status"] = envio == "unpacked" ? "UNPACKED" : "PACKED",
                ["shipping"] = new JsonObject
                {
                    ["type"] = tipo, ["carrier"] = new JsonObject { ["code"] = transportista, ["name"] = transportista == "locale" ? opcion : "Correo Argentino" },
                    ["option"] = new JsonObject { ["name"] = opcion, ["code"] = entrega },
                    ["pickup_details"] = tipo == "pickup" ? new JsonObject { ["name"] = opcion } : null,
                },
            }) : new JsonArray(),
            ["created_at"] = Fecha(modificado.AddHours(-2)), ["updated_at"] = Fecha(modificado),
            ["paid_at"] = pago == "paid" ? Fecha(modificado.AddHours(-1)) : null,
            ["products"] = new JsonArray(productos.Select(x => (JsonNode)x).ToArray()),
        };
        lock (cerrojo) Pedidos[id] = p;
        return p;
    }

    /// <summary>Tienda Nube escribe la zona sin «:» («+0000»).</summary>
    public static string Fecha(DateTimeOffset f) => f.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "+0000";

    // ——— Respuestas ———

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        var url = pedido.RequestUri!;
        var consulta = url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2))
            .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => p.Length > 1 ? Uri.UnescapeDataString(p[1]) : "");
        var cuerpo = pedido.Content is null ? null : await pedido.Content.ReadAsStringAsync(ct);
        var token = pedido.Headers.TryGetValues("Authorization", out var t) ? t.First() : null;
        var agente = pedido.Headers.TryGetValues("User-Agent", out var u) ? string.Join(" ", u) : null;
        var recibido = new PedidoTn(pedido.Method, url.AbsolutePath, consulta, token, agente, cuerpo);
        lock (cerrojo)
        {
            Recibidos.Add(recibido);
            for (var i = 0; i < fallas.Count; i++)
                if (fallas[i].Cuando(recibido))
                {
                    var f = fallas[i];
                    if (--f.Veces <= 0) fallas.RemoveAt(i); else fallas[i] = f;
                    return f.Respuesta();
                }
        }
        if (string.IsNullOrEmpty(agente)) return Json(HttpStatusCode.BadRequest, new { description = "User-Agent requerido" });

        if (url.AbsolutePath == "/apps/authorize/token") return Canjear(cuerpo);
        if (IpBloqueada is { } ip)
        {
            var r = Json(HttpStatusCode.Forbidden, new { code = 403, message = "Forbidden" });
            r.Headers.Add("X-Ip-Allowlist", "blocked");
            r.Headers.Add("X-Ip-Allowlist-Client-Ip", ip);
            return r;
        }
        (long Tienda, string? Alcances) duenio;
        lock (cerrojo)
            if (token is null || !token.StartsWith("Bearer ", StringComparison.Ordinal) || !Tokens.TryGetValue(token[7..], out duenio))
                return Json(HttpStatusCode.Unauthorized, new { code = 401, message = "Unauthorized" });
        var alcances = (duenio.Alcances ?? Alcances).Split(',');

        var partes = url.AbsolutePath.Trim('/').Split('/');
        // /2025-03/{tienda}/...: con el token de otra tienda, 401.
        if (partes.Length < 3 || partes[0] != "2025-03") return Json(HttpStatusCode.NotFound, new { code = 404 });
        if (partes[1] != duenio.Tienda.ToString(CultureInfo.InvariantCulture)) return Json(HttpStatusCode.Unauthorized, new { code = 401, message = "Unauthorized" });
        if (partes[2] is "orders" or "products" && !alcances.Contains($"read_{partes[2]}") && !alcances.Contains($"write_{partes[2]}"))
            return Json(HttpStatusCode.Forbidden, new { code = 403, message = "Forbidden" });
        lock (cerrojo)
        {
            return (partes[2], partes.Length) switch
            {
                ("store", 3) => Json(HttpStatusCode.OK, new
                {
                    id = duenio.Tienda, name = new { es = duenio.Tienda == Tienda ? NombreTienda : "Otra tienda" },
                    original_domain = "empire-pruebas.mitiendanube.com", email = "duenio@ejemplo.com",
                }),
                ("products", 3) when consulta.GetValueOrDefault("ids") is { } ids => Json(HttpStatusCode.OK, new JsonArray(ids.Split(',')
                    .Select(i => long.TryParse(i, out var n) && Productos.TryGetValue(n, out var p) ? (JsonNode)p.DeepClone() : null).Where(p => p is not null).Take(30).ToArray())),
                ("products", 3) => Json(HttpStatusCode.OK, new JsonArray()),
                ("orders", 3) => Lista(consulta),
                ("orders", 4) when long.TryParse(partes[3], out var id) => Pedidos.TryGetValue(id, out var p) ? Json(HttpStatusCode.OK, ConDespachos(p, consulta)) : Json(HttpStatusCode.NotFound, new { code = 404 }),
                ("webhooks", 3) when pedido.Method == HttpMethod.Post => CrearWebhook(cuerpo),
                ("webhooks", 3) => Json(HttpStatusCode.OK, new JsonArray(Webhooks.Select(w => (JsonNode)w.DeepClone()).ToArray())),
                _ => Json(HttpStatusCode.NotFound, new { code = 404 }),
            };
        }
    }

    private HttpResponseMessage Canjear(string? cuerpo)
    {
        var datos = JsonNode.Parse(cuerpo ?? "{}")!.AsObject();
        var codigo = datos["code"]?.GetValue<string>();
        lock (cerrojo)
        {
            if (datos["client_id"]?.GetValue<string>() != IdAplicacion || datos["client_secret"]?.GetValue<string>() != SecretoDePrueba ||
                datos["grant_type"]?.GetValue<string>() != "authorization_code" || codigo is null || !Codigos.Remove(codigo))
                return Json(HttpStatusCode.OK, new { error = "invalid_grant", error_description = "The authorization code has expired" });
        }
        return Json(HttpStatusCode.OK, new { access_token = TokenDePrueba, token_type = "bearer", scope = Alcances, user_id = Tienda });
    }

    /// <summary>Sin <c>aggregates=fulfillment_orders</c>, Tienda Nube manda sólo los Id de las órdenes de despacho.</summary>
    private static JsonObject ConDespachos(JsonObject p, Dictionary<string, string> c)
    {
        var copia = p.DeepClone().AsObject();
        if (c.GetValueOrDefault("aggregates") != "fulfillment_orders" && copia["fulfillments"] is JsonArray fo)
            copia["fulfillments"] = new JsonArray(fo.Select(x => (JsonNode?)JsonValue.Create(x!["id"]!.GetValue<string>())).ToArray());
        return copia;
    }

    private HttpResponseMessage Lista(Dictionary<string, string> c)
    {
        IEnumerable<JsonObject> lista = Pedidos.Values;
        string? Valor(JsonObject p, string k) => p[k]?.GetValue<string>();
        if (c.TryGetValue("payment_status", out var pago) && pago != "any") lista = lista.Where(p => Valor(p, "payment_status") == pago);
        if (c.TryGetValue("status", out var estado) && estado != "any") lista = lista.Where(p => Valor(p, "status") == estado);
        if (c.TryGetValue("shipping_status", out var envio) && envio != "any") lista = lista.Where(p => Valor(p, "shipping_status") == envio);
        // Como la tienda: el número, o un texto en el nombre del comprador.
        if (c.TryGetValue("q", out var q)) lista = lista.Where(p => p["number"]!.ToString() == q || (Valor(p, "contact_name") ?? "").Contains(q, StringComparison.OrdinalIgnoreCase));
        if (c.TryGetValue("updated_at_min", out var desde))
        {
            var minimo = DateTimeOffset.Parse(desde, CultureInfo.InvariantCulture);
            lista = lista.Where(p => DateTimeOffset.Parse(Valor(p, "updated_at")!.Insert(22, ":"), CultureInfo.InvariantCulture) >= minimo);
        }
        // Del más nuevo al más viejo, como la tienda.
        var todos = lista.OrderByDescending(p => p["id"]!.GetValue<long>()).ToList();
        var porPagina = Math.Min(int.Parse(c.GetValueOrDefault("per_page", "30"), CultureInfo.InvariantCulture), 200);
        var pagina = int.Parse(c.GetValueOrDefault("page", "1"), CultureInfo.InvariantCulture);
        var lote = todos.Skip((pagina - 1) * porPagina).Take(porPagina).ToList();
        if (lote.Count == 0 && pagina > 1) return Json(HttpStatusCode.NotFound, new { code = 404, description = "Last page is " + (pagina - 1) });
        var r = Json(HttpStatusCode.OK, new JsonArray(lote.Select(p => (JsonNode)ConDespachos(p, c)).ToArray()));
        r.Headers.Add("x-total-count", todos.Count.ToString(CultureInfo.InvariantCulture));
        r.Headers.Add("x-rate-limit-limit", "40");
        r.Headers.Add("x-rate-limit-remaining", "39");
        r.Headers.Add("x-rate-limit-reset", "500");
        return r;
    }

    private HttpResponseMessage CrearWebhook(string? cuerpo)
    {
        var datos = JsonNode.Parse(cuerpo ?? "{}")!.AsObject();
        var w = new JsonObject { ["id"] = ++webhooks, ["event"] = datos["event"]?.GetValue<string>(), ["url"] = datos["url"]?.GetValue<string>() };
        Webhooks.Add(w);
        return Json(HttpStatusCode.Created, w);
    }

    private static HttpResponseMessage Json(HttpStatusCode estado, object cuerpo) =>
        new(estado) { Content = new StringContent(cuerpo is JsonNode n ? n.ToJsonString() : JsonSerializer.Serialize(cuerpo), Encoding.UTF8, "application/json") };
}
