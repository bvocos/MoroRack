using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Api.Features.Productos.Dux;

namespace Api.Tests.Dux;

/// <summary>Un pedido que recibió el servidor falso.</summary>
internal sealed record PedidoDux(string Ruta, Dictionary<string, string> Consulta, string? Autorizacion)
{
    public string? Parametro(string clave) => Consulta.GetValueOrDefault(clave);
    public int Offset => int.Parse(Parametro("offset") ?? "0", CultureInfo.InvariantCulture);
}

// Datos del Dux falso con la forma documentada de ItemV2Dto (independiente de nuestro modelo).
internal sealed record PrecioFalso(long Id, string Nombre, decimal? Precio);
internal sealed record StockFalso(long Id, string Nombre, decimal? Disponible, long? IdDetItem = null, string? Talle = null, string? Color = null,
    string? CodBarraDetalle = null);
internal sealed record ItemFalso(string CodItem, string? Nombre, decimal? PorcIva, List<PrecioFalso> Precios, List<StockFalso> Stock,
    bool Habilitado = true, List<string>? CodigosBarra = null);

/// <summary>Variantes de formato que la documentación no descarta; el traductor tiene que aguantarlas todas.</summary>
internal sealed class FormatoDuxFalso
{
    /// <summary>Precios, stock, IVA e ids como texto ("800.0"), en lugar de números.</summary>
    public bool NumerosComoTexto { get; set; }
    /// <summary>
    /// Campos opcionales (porc_iva, codigos_barra, talle, color, cod_barra_detalle, id_det_item…) ausentes cuando no tienen
    /// valor; si no, van como null explícito.
    /// </summary>
    public bool OmitirOpcionalesVacios { get; set; }
    /// <summary>Ignora id_lista_precio e id_deposito: devuelve los precios de todas las listas y el stock de todos los depósitos.</summary>
    public bool MezclarListasYDepositos { get; set; }
    /// <summary>Incluye campos que no esperamos (rubro, proveedor, campo_nuevo…).</summary>
    public bool CamposExtra { get; set; }
}

/// <summary>
/// Dux falso en memoria para las pruebas (ninguna prueba usa la API real ni un token real). Responde como la API v2
/// documentada: <c>datos</c> + <c>paginacion</c> (offset/limit/hay_mas) + <c>id_solicitud</c>, errores en
/// <c>{ error: { codigo, mensaje, reintentar_en_segundos, id_solicitud } }</c>; permite programar fallas (429, 500…)
/// y variantes de formato (<see cref="Formato"/>).
/// </summary>
internal sealed class ServidorDuxFalso : HttpMessageHandler
{
    /// <summary>Token inventado: no es de ninguna cuenta de Dux.</summary>
    public const string TokenDePrueba = "token-falso-de-pruebas-0000-abcd";

    private readonly object cerrojo = new();
    private readonly List<(Func<PedidoDux, bool> Cuando, Func<PedidoDux, HttpResponseMessage> Respuesta, int Veces)> fallas = [];
    private int contador;

    public string TokenValido { get; set; } = TokenDePrueba;
    public FormatoDuxFalso Formato { get; } = new();
    public List<(long Id, string RazonSocial)> Empresas { get; } = [(123, "Empire Padel SRL")];
    public List<(long Id, long IdEmpresa, string Nombre)> Sucursales { get; } = [(1, 123, "Casa central"), (2, 123, "Showroom")];
    public List<(long Id, long IdEmpresa, string Nombre, bool IncluyeIva, bool Habilitado)> Listas { get; } =
    [
        (1, 123, "Lista general", true, true),
        (2, 123, "Mayorista", false, true),
        (3, 123, "Lista vieja", true, false),
        (9, 999, "Lista de otra empresa", true, true),
    ];
    public List<(long Id, long IdEmpresa, string Nombre, bool Habilitado)> Depositos { get; } = [(1, 123, "Depósito central", true), (2, 123, "Showroom", true)];
    public List<ItemFalso> Items { get; } = [];
    /// <summary>Fecha de última actualización de cada ítem (filtro <c>fecha_ult_actualizacion</c>).</summary>
    public Dictionary<string, DateOnly> ActualizadoEl { get; } = new(StringComparer.Ordinal);
    /// <summary>Si se define, cada respuesta lleva <c>X-RateLimit-Remaining</c> con este valor y <c>X-RateLimit-Reset</c>.</summary>
    public (int Restantes, long Reset)? Cupo { get; set; }
    public List<PedidoDux> Pedidos { get; } = [];
    /// <summary>Demora de cada respuesta (para provocar corridas simultáneas).</summary>
    public TimeSpan Demora { get; set; }

    public IEnumerable<PedidoDux> PedidosA(string ruta) { lock (cerrojo) return Pedidos.Where(p => p.Ruta == ruta).ToList(); }

    /// <summary>Reemplaza (o agrega) un ítem por su cod_item.</summary>
    public void Poner(ItemFalso item)
    {
        lock (cerrojo)
        {
            Items.RemoveAll(i => i.CodItem == item.CodItem);
            Items.Add(item);
        }
    }

    /// <summary>Programa una respuesta distinta para los pedidos que cumplan la condición (<paramref name="veces"/> veces).</summary>
    public void Fallar(Func<PedidoDux, bool> cuando, Func<PedidoDux, HttpResponseMessage> respuesta, int veces = int.MaxValue)
    {
        lock (cerrojo) fallas.Add((cuando, respuesta, veces));
    }

    public static HttpResponseMessage Limite(int? retryAfter, long? reintentarEnSegundos = null)
    {
        var r = Error(HttpStatusCode.TooManyRequests, "LIMITE_PETICIONES_EXCEDIDO",
            $"Se excedió el límite de peticiones. Reintentá en {retryAfter ?? reintentarEnSegundos ?? 1} segundos.", reintentarEnSegundos ?? retryAfter);
        if (retryAfter is { } s) r.Headers.TryAddWithoutValidation("Retry-After", s.ToString(CultureInfo.InvariantCulture));
        r.Headers.TryAddWithoutValidation("X-RateLimit-Limit", "5");
        r.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
        return r;
    }

    public static HttpResponseMessage Error(HttpStatusCode estado, string codigo, string mensaje, long? reintentar = null) =>
        new(estado)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                error = new { codigo, mensaje, detalle = Array.Empty<object>(), reintentar_en_segundos = reintentar, id_solicitud = $"req_error_{Guid.NewGuid():N}" }
            }), Encoding.UTF8, "application/json")
        };

    public static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // ───── Constructores de ítems ─────

    /// <summary>Ítem simple: precio en las listas 1 y 2 (80 %) y stock en los depósitos 1 y 2 (3 en el showroom).</summary>
    public static ItemFalso Item(string codItem, decimal precio, decimal stock, string? nombre = null, bool habilitado = true, decimal? porcIva = 21,
        List<string>? codigosBarra = null) =>
        new(codItem, nombre ?? $"Ítem {codItem}", porcIva,
            [new PrecioFalso(1, "Lista general", precio), new PrecioFalso(2, "Mayorista", Math.Round(precio * 0.8m, 2))],
            [new StockFalso(1, "Depósito central", stock), new StockFalso(2, "Showroom", 3)],
            habilitado, codigosBarra);

    /// <summary>Ítem con talles o colores: una fila de stock por detalle en el depósito 1 (y 1 unidad de cada uno en el showroom).</summary>
    public static ItemFalso ItemConDetalles(string codItem, decimal precio, params (long IdDetItem, string? Talle, string? Color, decimal Stock, string? CodBarra)[] detalles) =>
        new(codItem, $"Ítem {codItem}", 21, [new PrecioFalso(1, "Lista general", precio), new PrecioFalso(2, "Mayorista", Math.Round(precio * 0.8m, 2))],
            detalles.Select(d => new StockFalso(1, "Depósito central", d.Stock, d.IdDetItem, d.Talle, d.Color, d.CodBarra))
                .Concat(detalles.Select(d => new StockFalso(2, "Showroom", 1, d.IdDetItem, d.Talle, d.Color, d.CodBarra))).ToList());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Demora > TimeSpan.Zero) await Task.Delay(Demora, cancellationToken);
        var ruta = request.RequestUri!.AbsolutePath;
        ruta = ruta[(ruta.IndexOf("/v2/", StringComparison.Ordinal) + 1)..];
        var consulta = request.RequestUri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : ""));
        var pedido = new PedidoDux(ruta, consulta, request.Headers.Authorization?.ToString());
        HttpResponseMessage respuesta;
        lock (cerrojo)
        {
            Pedidos.Add(pedido);
            respuesta = Responder(pedido);
        }
        if (Cupo is { } cupo && !respuesta.Headers.Contains("X-RateLimit-Remaining"))
        {
            respuesta.Headers.TryAddWithoutValidation("X-RateLimit-Limit", "5");
            respuesta.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", cupo.Restantes.ToString(CultureInfo.InvariantCulture));
            respuesta.Headers.TryAddWithoutValidation("X-RateLimit-Reset", cupo.Reset.ToString(CultureInfo.InvariantCulture));
        }
        return respuesta;
    }

    private HttpResponseMessage Responder(PedidoDux pedido)
    {
        for (var i = 0; i < fallas.Count; i++)
        {
            var (cuando, respuesta, veces) = fallas[i];
            if (veces <= 0 || !cuando(pedido)) continue;
            fallas[i] = (cuando, respuesta, veces - 1);
            return respuesta(pedido);
        }
        if (pedido.Autorizacion != $"Bearer {TokenValido}")
            return Error(HttpStatusCode.Unauthorized, "NO_AUTORIZADO", "Token inválido o vencido.");

        return pedido.Ruta switch
        {
            "v2/empresas" => Pagina(pedido, Empresas.Select(e => Objeto(("id_empresa", Num(e.Id)), ("razon_social", e.RazonSocial), ("categoria_fiscal", "RESPONSABLE_INSCRIPTO"), ("cuit", "30712345679")))),
            "v2/sucursales" => Pagina(pedido, Sucursales.Where(s => pedido.Parametro("id_empresa") is not { } e || s.IdEmpresa.ToString(CultureInfo.InvariantCulture) == e)
                .Select(s => Objeto(("id_sucursal", Num(s.Id)), ("id_empresa", Num(s.IdEmpresa)), ("sucursal", s.Nombre)))),
            "v2/listas-precio-venta" => Pagina(pedido, Listas.Select(l => Objeto(("id_lista_precio_venta", Num(l.Id)), ("id_empresa", Num(l.IdEmpresa)),
                ("lista_precio_venta", l.Nombre), ("incluye_iva", l.IncluyeIva), ("descripcion", "Lista"), ("habilitado", l.Habilitado)))),
            "v2/depositos" => Pagina(pedido, Depositos.Select(d => Objeto(("id_deposito", Num(d.Id)), ("id_empresa", Num(d.IdEmpresa)), ("deposito", d.Nombre),
                ("direccion", "Calle Falsa 123"), ("habilitado", d.Habilitado)))),
            "v2/items" => Pagina(pedido, FiltrarItems(pedido).Select(ItemJson)),
            _ => Error(HttpStatusCode.NotFound, "NO_ENCONTRADO", $"No existe {pedido.Ruta}."),
        };
    }

    private List<ItemFalso> FiltrarItems(PedidoDux pedido)
    {
        var habilitado = pedido.Parametro("habilitado") != "false";
        IEnumerable<ItemFalso> items = Items;
        if (pedido.Parametro("cod_item") is { } cod) items = items.Where(i => i.CodItem == cod);
        else items = items.Where(i => i.Habilitado == habilitado);
        if (pedido.Parametro("fecha_ult_actualizacion") is { } fecha)
        {
            var desde = DateOnly.ParseExact(fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            items = items.Where(i => ActualizadoEl.TryGetValue(i.CodItem, out var f) && f >= desde);
        }
        if (Formato.MezclarListasYDepositos) return items.ToList();
        var lista = pedido.Parametro("id_lista_precio");
        var deposito = pedido.Parametro("id_deposito");
        return items.Select(i => i with
        {
            Precios = lista is null ? i.Precios : i.Precios.Where(p => p.Id.ToString(CultureInfo.InvariantCulture) == lista).ToList(),
            Stock = deposito is null ? i.Stock : i.Stock.Where(s => s.Id.ToString(CultureInfo.InvariantCulture) == deposito).ToList(),
        }).ToList();
    }

    private JsonObject ItemJson(ItemFalso i)
    {
        var item = Objeto(
            ("cod_item", i.CodItem), ("item", i.Nombre), ("codigos_barra", i.CodigosBarra is { Count: > 0 } c ? new JsonArray(c.Select(x => (JsonNode?)x).ToArray()) : null),
            ("costo", Num(1000m)), ("porc_iva", Num(i.PorcIva)),
            ("precios", new JsonArray(i.Precios.Select(p => (JsonNode?)Objeto(("id", Num(p.Id)), ("nombre", p.Nombre), ("precio", Num(p.Precio))))
                .ToArray())),
            ("stock", new JsonArray(i.Stock.Select(s => (JsonNode?)Objeto(("id", Num(s.Id)), ("nombre", s.Nombre),
                ("stock_real", Num(s.Disponible)), ("stock_reservado", Num(0m)), ("stock_disponible", Num(s.Disponible)),
                ("id_det_item", Num(s.IdDetItem)), ("cod_barra_detalle", s.CodBarraDetalle), ("talle", s.Talle), ("color", s.Color))).ToArray())),
            ("habilitado", i.Habilitado), ("fecha_creacion", "2025-09-18"), ("ctd_unidades_por_bulto", Num(1m)));
        if (Formato.CamposExtra)
        {
            item["rubro"] = new JsonObject { ["id"] = 4, ["nombre"] = "Paletas" };
            item["proveedor"] = new JsonObject { ["id_proveedor"] = 7, ["proveedor"] = "Proveedor de prueba" };
            item["campo_nuevo"] = "x";
        }
        return item;
    }

    /// <summary>Número JSON, o texto si <see cref="FormatoDuxFalso.NumerosComoTexto"/>.</summary>
    private object? Num(decimal? n) => n is null ? null
        : Formato.NumerosComoTexto ? (object)n.Value.ToString("0.0###", CultureInfo.InvariantCulture) : n.Value;
    private object? Num(long? n) => n is null ? null : Formato.NumerosComoTexto ? n.Value.ToString(CultureInfo.InvariantCulture) : n.Value;

    /// <summary>Objeto JSON; los campos sin valor se omiten, van en null o no según el formato.</summary>
    private JsonObject Objeto(params (string Campo, object? Valor)[] campos)
    {
        var o = new JsonObject();
        foreach (var (campo, valor) in campos)
        {
            if (valor is null)
            {
                if (!Formato.OmitirOpcionalesVacios) o[campo] = null;
                continue;
            }
            o[campo] = valor switch
            {
                JsonNode n => n,
                string s => JsonValue.Create(s),
                bool b => JsonValue.Create(b),
                decimal d => JsonValue.Create(d),
                long l => JsonValue.Create(l),
                int n => JsonValue.Create(n),
                _ => throw new ArgumentException(campo),
            };
        }
        return o;
    }

    private HttpResponseMessage Pagina(PedidoDux pedido, IEnumerable<JsonObject> todos)
    {
        var lista = todos.ToList();
        var offset = pedido.Offset;
        var limit = int.Parse(pedido.Parametro("limit") ?? "20", CultureInfo.InvariantCulture);
        if (limit > 50) return Error(HttpStatusCode.BadRequest, "VALIDACION", "El límite máximo es 50.");
        var datos = lista.Skip(offset).Take(limit).ToList();
        var cuerpo = new JsonObject
        {
            ["datos"] = new JsonArray(datos.Select(d => (JsonNode?)d).ToArray()),
            ["paginacion"] = new JsonObject { ["total"] = lista.Count, ["offset"] = offset, ["limit"] = limit, ["hay_mas"] = offset + datos.Count < lista.Count },
            ["id_solicitud"] = $"req_{Interlocked.Increment(ref contador):D4}",
        };
        return Json(cuerpo.ToJsonString());
    }

    // El HttpClientFactory rota los manejadores: éste vive lo que dura la prueba.
    protected override void Dispose(bool disposing) { }
}

/// <summary>EsperaDux que no espera: registra cada espera pedida para verificarla.</summary>
internal sealed class EsperaRegistrada() : EsperaDux(TimeProvider.System)
{
    private readonly List<TimeSpan> esperas = [];
    public IReadOnlyList<TimeSpan> Esperas { get { lock (esperas) return esperas.ToList(); } }
    /// <summary>Esperas largas (las pedidas por Dux o por reintentos), sin el espaciado de 200 ms entre pedidos.</summary>
    public IReadOnlyList<TimeSpan> EsperasLargas => Esperas.Where(e => e > EsperaDux.Espaciado + TimeSpan.FromMilliseconds(50)).ToList();

    public override Task Esperar(TimeSpan duracion, CancellationToken ct)
    {
        lock (esperas) esperas.Add(duracion);
        return Task.CompletedTask;
    }
}
