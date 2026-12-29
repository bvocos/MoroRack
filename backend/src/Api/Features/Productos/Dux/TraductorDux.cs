using System.Globalization;
using System.Text.Json;

namespace Api.Features.Productos.Dux;

// ───── Nuestro modelo de lo que viene de Dux (independiente del formato de la API) ─────

public sealed record DuxEmpresa(long IdEmpresa, string RazonSocial);
public sealed record DuxSucursal(long IdSucursal, long? IdEmpresa, string Sucursal);
public sealed record DuxListaPrecio(long IdListaPrecioVenta, long? IdEmpresa, string ListaPrecioVenta, bool? IncluyeIva, bool Habilitado);
public sealed record DuxDeposito(long IdDeposito, long? IdEmpresa, string Deposito, bool Habilitado);
public sealed record DuxErrorLeido(string? Codigo, string? Mensaje, long? ReintentarEnSegundos, string? IdSolicitud);

/// <summary>Con qué lista y depósito se leyeron los ítems (para elegir el precio y el stock que corresponden).</summary>
public sealed record ContextoItemsDux(long? IdListaPrecio, long? IdDeposito, bool ListaIncluyeIva, bool HabilitadoSiFalta = true);

/// <summary>
/// Un ítem de Dux ya traducido. <see cref="Precio"/> es el de la lista elegida con IVA (si la lista no lo incluye, se le
/// suma el del ítem). Un ítem sin talle ni color tiene un solo detalle con <c>IdDetItem</c> nulo.
/// </summary>
public sealed record ItemDuxLeido(string CodItem, string Nombre, bool Habilitado, decimal? PorcIva, decimal? Precio, decimal? PrecioLista,
    IReadOnlyList<string> CodigosBarra, IReadOnlyList<DetalleDuxLeido> Detalles, IReadOnlyList<string> Problemas)
{
    public bool TieneTalleOColor => Detalles.Any(d => d.IdDetItem is not null);
}

/// <param name="Stock">Disponible en el depósito elegido; null si Dux no mandó fila de ese depósito.</param>
public sealed record DetalleDuxLeido(long? IdDetItem, string? Talle, string? Color, string? CodigoBarra, decimal? Stock);

/// <summary>
/// Única traducción entre el formato de la API v2 de Dux y nuestro modelo: nombres de los campos, tipos (números que
/// pueden llegar como texto, booleanos, campos ausentes o null), filas de stock por depósito y por talle/color, precios
/// por lista e IVA. Si el diagnóstico con el token real muestra diferencias con la documentación, se corrigen acá sin
/// tocar el cliente, el motor, la vinculación ni el panel.
/// </summary>
public static class TraductorDux
{
    // Campos que lee esta clase (el diagnóstico los compara con lo que manda Dux).
    public static readonly string[] CamposEnvoltorio = ["datos", "paginacion", "id_solicitud"];
    public static readonly string[] CamposItem = ["cod_item", "item", "codigos_barra", "porc_iva", "precios", "stock", "habilitado"];
    public static readonly string[] CamposPrecio = ["id", "precio"];
    public static readonly string[] CamposStock = ["id", "stock_disponible", "id_det_item", "talle", "color", "cod_barra_detalle"];
    /// <summary>Sin estos, el ítem no se puede sincronizar.</summary>
    public static readonly string[] ImprescindiblesItem = ["cod_item", "precios", "stock"];

    // ───── Envoltorio de las respuestas ─────

    public static IReadOnlyList<JsonElement> Datos(JsonElement cuerpo) =>
        Valor(cuerpo, "datos") is { ValueKind: JsonValueKind.Array } datos ? datos.EnumerateArray().Select(e => e.Clone()).ToList() : [];

    public static bool HayMas(JsonElement cuerpo) =>
        Valor(cuerpo, "paginacion") is { } p && Booleano(p, "hay_mas") == true;

    public static string? IdSolicitud(JsonElement cuerpo) => Texto(cuerpo, "id_solicitud");

    public static DuxErrorLeido? Error(string cuerpo)
    {
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            if (Valor(doc.RootElement, "error") is not { ValueKind: JsonValueKind.Object } e) return null;
            return new DuxErrorLeido(Texto(e, "codigo"), Texto(e, "mensaje"), (long?)Numero(e, "reintentar_en_segundos"), Texto(e, "id_solicitud"));
        }
        catch (JsonException) { return null; }
    }

    // ───── Configuración ─────

    public static DuxEmpresa? Empresa(JsonElement e) => Entero(e, "id_empresa") is { } id
        ? new DuxEmpresa(id, Texto(e, "razon_social") ?? $"Empresa {id}") : null;

    public static DuxSucursal? Sucursal(JsonElement e) => Entero(e, "id_sucursal") is { } id
        ? new DuxSucursal(id, Entero(e, "id_empresa"), Texto(e, "sucursal") ?? $"Sucursal {id}") : null;

    public static DuxListaPrecio? ListaPrecio(JsonElement e) => Entero(e, "id_lista_precio_venta") is { } id
        ? new DuxListaPrecio(id, Entero(e, "id_empresa"), Texto(e, "lista_precio_venta") ?? $"Lista {id}", Booleano(e, "incluye_iva"),
            Booleano(e, "habilitado") ?? true) : null;

    public static DuxDeposito? Deposito(JsonElement e) => Entero(e, "id_deposito") is { } id
        ? new DuxDeposito(id, Entero(e, "id_empresa"), Texto(e, "deposito") ?? $"Depósito {id}", Booleano(e, "habilitado") ?? true) : null;

    // ───── Ítems ─────

    public static ItemDuxLeido Item(JsonElement item, ContextoItemsDux contexto)
    {
        var problemas = new List<string>();
        var codItem = Texto(item, "cod_item") ?? "";
        if (codItem.Length == 0) problemas.Add("El ítem no tiene cod_item.");
        var nombre = Texto(item, "item") ?? codItem;
        var habilitado = Booleano(item, "habilitado") ?? contexto.HabilitadoSiFalta;
        var porcIva = Numero(item, "porc_iva");

        // Precio: el de la lista elegida (Dux puede mandar también las otras listas).
        decimal? precioLista = null;
        if (contexto.IdListaPrecio is { } idLista)
        {
            var precios = Arreglo(item, "precios").Where(p => Entero(p, "id") == idLista).Select(p => Numero(p, "precio")).ToList();
            precioLista = precios.FirstOrDefault(p => p is not null);
            if (Valor(item, "precios") is null) problemas.Add("No vino el campo precios.");
            else if (precios.Count == 0) problemas.Add($"No tiene precio en la lista {idLista}.");
            else if (precioLista is null) problemas.Add($"El precio de la lista {idLista} no es un número.");
        }
        decimal? precio = precioLista;
        if (precioLista is { } p0 && !contexto.ListaIncluyeIva)
        {
            if (porcIva is { } iva) precio = Math.Round(p0 * (1 + iva / 100m), 2, MidpointRounding.AwayFromZero);
            else
            {
                precio = null;
                problemas.Add("La lista no incluye IVA y el ítem no informa porc_iva: no se puede calcular el precio final.");
            }
        }

        // Stock: filas por depósito y, si el ítem tiene talles o colores, por detalle (id_det_item).
        var filas = Arreglo(item, "stock").Select(f => new
        {
            Deposito = Entero(f, "id"),
            IdDetItem = Entero(f, "id_det_item"),
            Talle = TextoLimpio(f, "talle"),
            Color = TextoLimpio(f, "color"),
            CodigoBarra = Texto(f, "cod_barra_detalle"),
            Disponible = Numero(f, "stock_disponible"),
        }).ToList();
        if (Valor(item, "stock") is null) problemas.Add("No vino el campo stock.");
        var sinId = filas.Where(f => f.IdDetItem is null && (f.Talle is not null || f.Color is not null)).ToList();
        if (sinId.Count > 0) problemas.Add("Hay filas de stock con talle o color pero sin id_det_item: se ignoran.");
        filas = filas.Except(sinId).ToList();

        var detalles = new List<DetalleDuxLeido>();
        foreach (var grupo in filas.GroupBy(f => f.IdDetItem).OrderBy(g => g.Key is null ? 0 : 1).ThenBy(g => g.Key))
        {
            var delDeposito = contexto.IdDeposito is { } dep ? grupo.Where(f => f.Deposito == dep).ToList() : [];
            var disponibles = delDeposito.Select(f => f.Disponible).OfType<decimal>().Distinct().ToArray();
            if (disponibles.Length > 1)
                problemas.Add($"Stock contradictorio del depósito {contexto.IdDeposito} para el detalle {grupo.Key?.ToString() ?? "único"}. Se deja sin dato.");
            decimal? stock = disponibles.Length == 1 ? disponibles[0] : null;
            detalles.Add(new DetalleDuxLeido(grupo.Key, grupo.Select(f => f.Talle).FirstOrDefault(t => t is not null),
                grupo.Select(f => f.Color).FirstOrDefault(c => c is not null), grupo.Select(f => f.CodigoBarra).FirstOrDefault(c => c is not null), stock));
        }
        // Si tiene talles o colores, la fila sin detalle (si la hubiera) no representa una variante.
        if (detalles.Any(d => d.IdDetItem is not null)) detalles.RemoveAll(d => d.IdDetItem is null);
        if (detalles.Count == 0) detalles.Add(new DetalleDuxLeido(null, null, null, null, null));

        var codigos = Arreglo(item, "codigos_barra").Select(c => c.ValueKind == JsonValueKind.String ? c.GetString()?.Trim() : c.ToString())
            .Where(c => !string.IsNullOrEmpty(c)).Select(c => c!).Distinct().ToList();
        return new ItemDuxLeido(codItem, nombre, habilitado, porcIva, precio, precioLista, codigos, detalles, problemas);
    }

    // ───── Lectura tolerante de valores ─────

    internal static JsonElement? Valor(JsonElement objeto, string campo) =>
        objeto.ValueKind == JsonValueKind.Object && objeto.TryGetProperty(campo, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? v : null;

    internal static IEnumerable<JsonElement> Arreglo(JsonElement objeto, string campo) =>
        Valor(objeto, campo) is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    /// <summary>Texto recortado; un número se toma como texto. Vacío = null.</summary>
    internal static string? Texto(JsonElement objeto, string campo)
    {
        var texto = Valor(objeto, campo) switch
        {
            { ValueKind: JsonValueKind.String } s => s.GetString(),
            { ValueKind: JsonValueKind.Number } n => n.GetRawText(),
            _ => null,
        };
        texto = texto?.Trim();
        return string.IsNullOrEmpty(texto) ? null : texto;
    }

    /// <summary>Texto con los espacios internos repetidos colapsados (talles y colores como «XL » o «Azul  marino»).</summary>
    private static string? TextoLimpio(JsonElement objeto, string campo) =>
        Texto(objeto, campo) is { } t ? string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : null;

    /// <summary>Número JSON, o texto con punto decimal ("800.0") o con formato argentino ("1.234,56").</summary>
    internal static decimal? Numero(JsonElement objeto, string campo) => Valor(objeto, campo) switch
    {
        { ValueKind: JsonValueKind.Number } n => n.TryGetDecimal(out var d) ? d : null,
        { ValueKind: JsonValueKind.String } s => NumeroDeTexto(s.GetString()),
        _ => null,
    };

    internal static decimal? NumeroDeTexto(string? texto)
    {
        texto = texto?.Trim();
        if (string.IsNullOrEmpty(texto)) return null;
        const NumberStyles estilo = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (!texto.Contains(',') && decimal.TryParse(texto, estilo, CultureInfo.InvariantCulture, out var d)) return d;
        // Con coma decimal: los puntos son separadores de miles.
        if (texto.Count(c => c == ',') == 1 && decimal.TryParse(texto.Replace(".", "").Replace(',', '.'), estilo, CultureInfo.InvariantCulture, out d))
            return d;
        return null;
    }

    internal static long? Entero(JsonElement objeto, string campo) => Numero(objeto, campo) is { } n && n == decimal.Truncate(n) && n is >= long.MinValue and <= long.MaxValue
        ? (long)n : null;

    private static bool? Booleano(JsonElement objeto, string campo) => Valor(objeto, campo) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.String } s => s.GetString()?.Trim().ToUpperInvariant() switch
        {
            "TRUE" or "SI" or "SÍ" or "S" or "1" => true,
            "FALSE" or "NO" or "N" or "0" => false,
            _ => null,
        },
        { ValueKind: JsonValueKind.Number } n => n.GetRawText() switch { "1" => true, "0" => false, _ => null },
        _ => null,
    };
}
