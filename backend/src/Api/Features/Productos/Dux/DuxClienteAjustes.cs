using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Api.Features.Productos.Dux;

public sealed record DuxPersonal(long IdPersonal, string Nombre);

/// <summary>Un ítem de un ingreso o egreso de stock, tal como lo devuelve el detalle.</summary>
public sealed record DuxItemMovimiento(string? CodItem, long? IdDetItem, string? Tipo, decimal? Cantidad);
public sealed record DuxMovimientoStock(long Id, string? CodExterno, string? Estado, IReadOnlyList<DuxItemMovimiento> Items);
/// <summary>Un ítem de un ajuste de stock cargado en Dux (<c>GET /v2/ajustes-stock/{id}/detalles</c>).</summary>
public sealed record DuxItemAjuste(string? CodItem, long? IdDetItem, decimal? Variacion);

public enum ResultadoEnvioDux
{
    /// <summary>201: Dux lo registró.</summary>
    Registrado,
    /// <summary>Dux contestó que no lo registró (400, 401, 403, 409): se puede corregir y volver a intentar.</summary>
    Rechazado,
    /// <summary>429: Dux no lo procesó por el límite de pedidos. No se reintenta acá: queda para aprobar de nuevo.</summary>
    Limitado,
    /// <summary>No se sabe (503, 5xx, corte, tiempo agotado, respuesta que no se entiende): hay que buscarlo antes de reintentar.</summary>
    Dudoso,
}

public sealed record EnvioDux(ResultadoEnvioDux Resultado, long? Id, int? Estado, string Mensaje, string? Codigo, string? IdSolicitud);

/// <summary>
/// La única escritura en Dux: ajustes de stock aprobados (autorizada el 28/12/2026). El POST se manda una sola vez: ante un
/// 503, un corte o una respuesta dudosa no se reintenta acá; quien llama busca el <c>cod_externo</c> en Dux antes de volver a
/// intentar. Tampoco ante un 429: esperar podría pasar el plazo en que otro retoma el ajuste, y saldrían los dos.
/// </summary>
public sealed partial class DuxCliente
{
    public const string RutaIngresosEgresos = "v2/ingresos-egresos-stock";

    public async Task<DuxListado<DuxPersonal>> Personales(string token, CancellationToken ct) =>
        new((await Todo(token, "v2/personales", [], ct)).Datos.Select(Personal).OfType<DuxPersonal>().ToList(), []);

    private static DuxPersonal? Personal(JsonElement e) => TraductorDux.Entero(e, "id_personal") is { } id
        ? new DuxPersonal(id, string.Join(" ", new[] { TraductorDux.Texto(e, "nombre"), TraductorDux.Texto(e, "apellido_razon_social") }
            .Where(t => !string.IsNullOrWhiteSpace(t))) is { Length: > 0 } n ? n : $"Personal {id}")
        : null;

    /// <summary>El stock disponible de un artículo en el depósito, leído en este momento. Null si Dux no lo informa.</summary>
    public async Task<decimal?> StockDe(string token, string codItem, long? idDetItem, long idDeposito, CancellationToken ct)
    {
        var lectura = await Todo(token, "v2/items", ParametrosItems(null, idDeposito, habilitados: null, codItem: codItem), ct);
        var item = lectura.Datos.Select(i => TraductorDux.Item(i, new ContextoItemsDux(null, idDeposito, false)))
            .FirstOrDefault(i => string.Equals(i.CodItem, codItem, StringComparison.OrdinalIgnoreCase));
        return item?.Detalles.FirstOrDefault(d => d.IdDetItem == idDetItem)?.Stock;
    }

    /// <summary>
    /// Los ingresos y egresos emitidos entre esas fechas (de Argentina, inclusive), filtrados por código externo exacto o por
    /// producto (búsqueda parcial). Dux da las fechas sin hora: no sirven para saber si uno es anterior o posterior a un momento.
    /// </summary>
    public async Task<List<(long Id, string? CodExterno)>> Movimientos(string token, DateOnly desde, DateOnly hasta,
        long? idDeposito, string? codExterno, string? producto, CancellationToken ct)
    {
        var lectura = await Todo(token, RutaIngresosEgresos,
        [
            ("fecha_desde", desde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("fecha_hasta", hasta.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("id_deposito", idDeposito?.ToString(CultureInfo.InvariantCulture)), ("cod_externo", codExterno), ("producto", producto), ("estado", "EMITIDO"),
        ], ct);
        return lectura.Datos.Select(m => (Id: TraductorDux.Entero(m, "id_ingreso_egreso_stock"), CodExterno: TraductorDux.Texto(m, "cod_externo")))
            .Where(m => m.Id is not null).Select(m => (m.Id!.Value, m.CodExterno)).ToList();
    }

    /// <summary>Los ajustes de stock emitidos en Dux entre esas fechas (inclusive), de ese depósito y producto: sus números.</summary>
    public async Task<List<long>> AjustesDeStock(string token, DateOnly desde, DateOnly hasta, long? idDeposito, string? producto, CancellationToken ct)
    {
        var lectura = await Todo(token, "v2/ajustes-stock",
        [
            ("fecha_desde", desde.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("fecha_hasta", hasta.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("id_deposito", idDeposito?.ToString(CultureInfo.InvariantCulture)), ("producto", producto),
        ], ct);
        return lectura.Datos.Select(a => TraductorDux.Entero(a, "id_ajuste_stock")).OfType<long>().ToList();
    }

    /// <summary>Los ítems de un ajuste de stock de Dux.</summary>
    public async Task<List<DuxItemAjuste>> DetallesDeAjuste(string token, long id, CancellationToken ct) =>
        (await Todo(token, $"v2/ajustes-stock/{id.ToString(CultureInfo.InvariantCulture)}/detalles", [], ct)).Datos
            .Select(i => new DuxItemAjuste(TraductorDux.Texto(i, "cod_item"), TraductorDux.Entero(i, "id_det_item"), TraductorDux.Numero(i, "variacion"))).ToList();

    /// <summary>El detalle de un ingreso o egreso, con sus ítems.</summary>
    public async Task<DuxMovimientoStock?> Movimiento(string token, long id, CancellationToken ct)
    {
        var cuerpo = await Pedir(token, $"{RutaIngresosEgresos}/{id.ToString(CultureInfo.InvariantCulture)}", ct);
        var d = cuerpo.TryGetProperty("datos", out var datos) && datos.ValueKind == JsonValueKind.Object ? datos : cuerpo;
        if (TraductorDux.Entero(d, "id_ingreso_egreso_stock") is not { } leido) return null;
        var items = d.TryGetProperty("items", out var lista) && lista.ValueKind == JsonValueKind.Array
            ? lista.EnumerateArray().Select(i => new DuxItemMovimiento(TraductorDux.Texto(i, "cod_item"), TraductorDux.Entero(i, "id_det_item"),
                TraductorDux.Texto(i, "tipo"), TraductorDux.Numero(i, "cantidad"))).ToList()
            : [];
        return new DuxMovimientoStock(leido, TraductorDux.Texto(d, "cod_externo"), TraductorDux.Texto(d, "estado"), items);
    }

    /// <summary>Manda un ingreso o egreso una sola vez (ni ante un 429 se reintenta). Nunca lanza por la respuesta de Dux: devuelve qué pasó.</summary>
    public async Task<EnvioDux> CrearIngresoEgreso(string token, object cuerpo, CancellationToken ct)
    {
        {
            await espera.AntesDePedir(ct);
            using var pedido = new HttpRequestMessage(HttpMethod.Post, RutaIngresosEgresos) { Content = JsonContent.Create(cuerpo) };
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            pedido.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpResponseMessage respuesta;
            try { respuesta = await http.SendAsync(pedido, ct); }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                log.LogWarning("Dux no respondió el ingreso/egreso de stock: queda por confirmar.");
                return new(ResultadoEnvioDux.Dudoso, null, null, $"Dux no respondió ({ex.GetType().Name}).", null, null);
            }
            using (respuesta)
            {
                espera.DespuesDeResponder(respuesta.Headers);
                var texto = await respuesta.Content.ReadAsStringAsync(ct);
                var estado = (int)respuesta.StatusCode;
                if (respuesta.StatusCode == HttpStatusCode.Created || respuesta.IsSuccessStatusCode)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(texto);
                        var datos = doc.RootElement.TryGetProperty("datos", out var d) ? d : doc.RootElement;
                        if (TraductorDux.Entero(datos, "id_ingreso_egreso_stock") is { } id)
                            return new(ResultadoEnvioDux.Registrado, id, estado, "Registrado en Dux.", null, TraductorDux.IdSolicitud(doc.RootElement));
                    }
                    catch (JsonException) { }
                    return new(ResultadoEnvioDux.Dudoso, null, estado, "Dux respondió sin el número del movimiento.", null, null);
                }
                var error = TraductorDux.Error(texto);
                var mensaje = error?.Mensaje is { Length: > 0 } m ? m : $"Dux respondió {estado}.";
                var resultado = estado == 429 ? ResultadoEnvioDux.Limitado
                    : estado is 400 or 401 or 403 or 404 or 409 or 422 ? ResultadoEnvioDux.Rechazado : ResultadoEnvioDux.Dudoso;
                return new(resultado, null, estado, mensaje, error?.Codigo, error?.IdSolicitud);
            }
        }
    }
}
