using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Api.Features.Pedidos.TiendaNube;

public enum TipoErrorTiendaNube { NoAutorizado, SinPermiso, IpBloqueada, SinPago, NoEncontrado, Rechazado, LimiteAgotado, ErrorServidor, SinConexion, RespuestaInvalida }

public sealed class TiendaNubeException(TipoErrorTiendaNube tipo, string mensaje, string? ip = null) : Exception(mensaje)
{
    public TipoErrorTiendaNube Tipo { get; } = tipo;
    /// <summary>Con <see cref="TipoErrorTiendaNube.IpBloqueada"/>: la IP con la que Tienda Nube vio llegar a MoroRack.</summary>
    public string? Ip { get; } = ip;
}

/// <summary>Lo que devuelve Tienda Nube al canjear el código de autorización.</summary>
public sealed record TokenTiendaNube(string Token, long IdTienda, string Alcances);

/// <summary>
/// Cliente de la API de Tienda Nube (versión <see cref="Version"/>, verificada en la documentación oficial el 23/12/2026).
/// Sólo lee. Respeta el límite de pedidos (cubeta de 40 que se vacía a 2 por segundo, por tienda y aplicación): lee
/// <c>x-rate-limit-remaining</c> y <c>x-rate-limit-reset</c>, espera antes de llenarla y, ante un 429, espera y reintenta.
/// </summary>
public sealed class ClienteTiendaNube(HttpClient http, EsperaTiendaNube espera, IConfiguration configuracion, ILogger<ClienteTiendaNube> log)
{
    public const string Version = "2025-03";
    public const string UrlApiPorDefecto = $"https://api.tiendanube.com/{Version}/";
    public const string UrlAutorizacionPorDefecto = "https://www.tiendanube.com/apps/";
    /// <summary>
    /// El encabezado del token. La documentación de la versión 2025-03 dice <c>Authorization: Bearer</c>; las versiones
    /// viejas usaban <c>Authentication: bearer</c>. Está en un solo lugar para poder cambiarlo.
    /// </summary>
    public const string EncabezadoToken = "Authorization";
    public const string PrefijoToken = "Bearer ";
    /// <summary>Tienda Nube pide identificar la aplicación y cómo contactarla; sin User-Agent responde 400.</summary>
    public const string UserAgentPorDefecto = "MoroRack (https://github.com/bvocos/MoroRack)";
    public const int PorPagina = 200;
    /// <summary>Tienda Nube no devuelve más de 10.000 resultados por consulta: 50 páginas de 200.</summary>
    public const int PaginasMaximas = 50;
    public const int ReintentosPorLimite = 6;
    public const int ReintentosPorFalla = 3;

    private string UrlAutorizacionBase => configuracion["TiendaNube:UrlAutorizacion"] ?? UrlAutorizacionPorDefecto;
    private string UserAgent => configuracion["TiendaNube:UserAgent"] ?? UserAgentPorDefecto;

    /// <summary>Adonde se manda al administrador para que la tienda autorice la aplicación.</summary>
    public string UrlAutorizacion(string idAplicacion, string estado) =>
        $"{UrlAutorizacionBase}{Uri.EscapeDataString(idAplicacion)}/authorize?state={Uri.EscapeDataString(estado)}";

    /// <summary>Canjea el código (vale 5 minutos) por el token, que no vence.</summary>
    public async Task<TokenTiendaNube> Canjear(string idAplicacion, string secreto, string codigo, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, $"{UrlAutorizacionBase}authorize/token")
        {
            Content = JsonContent.Create(new Dictionary<string, string>
                { ["client_id"] = idAplicacion, ["client_secret"] = secreto, ["grant_type"] = "authorization_code", ["code"] = codigo }),
        };
        pedido.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        HttpResponseMessage respuesta;
        try { respuesta = await http.SendAsync(pedido, ct); }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new TiendaNubeException(TipoErrorTiendaNube.SinConexion, $"No se pudo conectar con Tienda Nube ({ex.Message}).");
        }
        using (respuesta)
        {
            var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
            JsonElement datos;
            try { datos = JsonDocument.Parse(cuerpo).RootElement.Clone(); }
            catch (JsonException) { throw new TiendaNubeException(TipoErrorTiendaNube.RespuestaInvalida, "Tienda Nube devolvió una respuesta que no se pudo leer."); }
            // Un código vencido o ya usado vuelve con 200 y un «error» en el cuerpo, o con 4xx.
            if (!respuesta.IsSuccessStatusCode || datos.ValueKind != JsonValueKind.Object || Texto(datos, "access_token") is not { Length: > 0 } token)
            {
                var motivo = datos.ValueKind == JsonValueKind.Object ? Texto(datos, "error_description") ?? Texto(datos, "error") : null;
                throw new TiendaNubeException(TipoErrorTiendaNube.Rechazado,
                    $"Tienda Nube no entregó el token{(motivo is null ? "" : $": {motivo}")}. Volvé a conectar (el código vence a los 5 minutos).");
            }
            if ((LectorTiendaNube.Numero(datos, "user_id") ?? LectorTiendaNube.Numero(datos, "store_id")) is not { } tienda)
                throw new TiendaNubeException(TipoErrorTiendaNube.RespuestaInvalida, "Tienda Nube no dijo qué tienda autorizó la aplicación.");
            return new TokenTiendaNube(token, tienda, Texto(datos, "scope") ?? "");
        }
    }

    /// <summary>Los datos de la tienda (no piden ningún permiso): para mostrar su nombre y confirmar que es la correcta.</summary>
    public Task<JsonElement> Tienda(long tienda, string token, CancellationToken ct) => Pedir(token, $"{tienda}/store", ct);

    /// <summary>Un pedido y un producto, para probar los permisos del token. Si la tienda no tiene ninguno, la lista vuelve vacía.</summary>
    public Task<JsonElement> UnPedido(long tienda, string token, CancellationToken ct) => Pedir(token, $"{tienda}/orders?per_page=1", ct);
    public Task<JsonElement> UnProducto(long tienda, string token, CancellationToken ct) => Pedir(token, $"{tienda}/products?per_page=1", ct);

    /// <summary>Hasta 30 productos por Id, sólo con sus fotos y variantes (la documentación permite 30 Id por consulta).</summary>
    public const int ProductosPorConsulta = 30;
    public Task<JsonElement> Productos(long tienda, string token, IReadOnlyCollection<long> ids, CancellationToken ct) =>
        Pedir(token, $"{tienda}/products?ids={string.Join(',', ids.Select(i => i.ToString(CultureInfo.InvariantCulture)))}&per_page={ProductosPorConsulta}&fields=id,images,variants", ct);

    public Task<JsonElement> Pedido(long tienda, string token, long id, CancellationToken ct) =>
        Pedir(token, $"{tienda}/orders/{id}?{ConDespachos}", ct);

    /// <summary>
    /// Las órdenes de despacho dicen cómo se entrega (retiro en un local de la tienda, sucursal del correo o a domicilio).
    /// Sin este agregado, Tienda Nube manda sólo sus Id.
    /// </summary>
    public const string ConDespachos = "aggregates=fulfillment_orders";

    /// <summary>Todas las páginas (de a 200, hasta 10.000). <paramref name="maximo"/> corta antes.</summary>
    public async Task<List<JsonElement>> Pedidos(long tienda, string token, IEnumerable<(string Clave, string? Valor)> filtros, CancellationToken ct,
        int? maximo = null)
    {
        var parametros = filtros.Where(f => !string.IsNullOrEmpty(f.Valor)).ToList();
        var todos = new List<JsonElement>();
        for (var pagina = 1; pagina <= PaginasMaximas; pagina++)
        {
            var consulta = string.Join("&", parametros.Append(("aggregates", "fulfillment_orders")).Append(("per_page", PorPagina.ToString(CultureInfo.InvariantCulture)))
                .Append(("page", pagina.ToString(CultureInfo.InvariantCulture))).Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2!)}"));
            JsonElement lote;
            try { lote = await Pedir(token, $"{tienda}/orders?{consulta}", ct); }
            // Pasada la última página, Tienda Nube responde 404.
            catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoEncontrado && pagina > 1) { break; }
            if (lote.ValueKind != JsonValueKind.Array)
                throw new TiendaNubeException(TipoErrorTiendaNube.RespuestaInvalida, "Tienda Nube no devolvió una lista de pedidos.");
            todos.AddRange(lote.EnumerateArray());
            if (maximo is { } tope && todos.Count >= tope) return todos.Take(tope).ToList();
            if (lote.GetArrayLength() < PorPagina) break;
        }
        return todos;
    }

    public Task<JsonElement> Webhooks(long tienda, string token, CancellationToken ct) => Pedir(token, $"{tienda}/webhooks?per_page={PorPagina}", ct);

    /// <summary>Lo único que se escribe en Tienda Nube: dónde avisar. No toca pedidos, productos ni stock.</summary>
    public Task<JsonElement> CrearWebhook(long tienda, string token, string evento, string url, CancellationToken ct) =>
        Pedir(token, $"{tienda}/webhooks", ct, HttpMethod.Post, new { @event = evento, url });

    private async Task<JsonElement> Pedir(string token, string ruta, CancellationToken ct, HttpMethod? metodo = null, object? cuerpo = null)
    {
        var porLimite = 0;
        var porFalla = 0;
        while (true)
        {
            await espera.AntesDePedir(ct);
            using var pedido = new HttpRequestMessage(metodo ?? HttpMethod.Get, ruta);
            pedido.Headers.TryAddWithoutValidation(EncabezadoToken, PrefijoToken + token);
            pedido.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            pedido.Headers.Accept.ParseAdd("application/json");
            if (cuerpo is not null) pedido.Content = JsonContent.Create(cuerpo);
            HttpResponseMessage respuesta;
            try { respuesta = await http.SendAsync(pedido, ct); }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                if (++porFalla > ReintentosPorFalla)
                    throw new TiendaNubeException(TipoErrorTiendaNube.SinConexion, $"No se pudo conectar con Tienda Nube ({ex.Message}).");
                log.LogWarning("Tienda Nube sin respuesta; reintento {Intento}.", porFalla);
                await espera.Esperar(TimeSpan.FromSeconds(Math.Pow(2, porFalla - 1)), ct);
                continue;
            }
            using (respuesta)
            {
                var vaciar = espera.DespuesDeResponder(respuesta);
                var texto = await respuesta.Content.ReadAsStringAsync(ct);
                if (respuesta.IsSuccessStatusCode)
                {
                    try { return JsonDocument.Parse(texto).RootElement.Clone(); }
                    catch (JsonException) { throw new TiendaNubeException(TipoErrorTiendaNube.RespuestaInvalida, "Tienda Nube devolvió una respuesta que no se pudo leer."); }
                }
                switch (respuesta.StatusCode)
                {
                    case HttpStatusCode.TooManyRequests:
                        if (++porLimite > ReintentosPorLimite)
                            throw new TiendaNubeException(TipoErrorTiendaNube.LimiteAgotado, "Tienda Nube siguió limitando los pedidos después de varios reintentos.");
                        await espera.Esperar(vaciar ?? TimeSpan.FromSeconds(1), ct);
                        continue;
                    case HttpStatusCode.Unauthorized:
                        throw new TiendaNubeException(TipoErrorTiendaNube.NoAutorizado,
                            "Tienda Nube rechazó el token: es inválido o lo revocaron. Cargá uno nuevo en la pantalla Tienda Nube.");
                    // La lista de IP permitidas de las aplicaciones del portal de socios: reintentar no sirve hasta que se agregue la IP.
                    case HttpStatusCode.Forbidden when IpBloqueada(respuesta) is { } ip:
                        throw new TiendaNubeException(TipoErrorTiendaNube.IpBloqueada,
                            $"Tienda Nube bloqueó la consulta por la lista de IP permitidas de la aplicación. MoroRack sale con la IP {ip}: " +
                            "agregala a la lista en el portal de socios o conectá con una aplicación a medida.", ip);
                    case HttpStatusCode.Forbidden:
                        throw new TiendaNubeException(TipoErrorTiendaNube.SinPermiso, "Tienda Nube no dio permiso para esa consulta (403).");
                    case HttpStatusCode.PaymentRequired:
                        throw new TiendaNubeException(TipoErrorTiendaNube.SinPago, "Tienda Nube suspendió la tienda o la aplicación por falta de pago.");
                    case HttpStatusCode.NotFound:
                        throw new TiendaNubeException(TipoErrorTiendaNube.NoEncontrado, "Tienda Nube no encontró lo pedido.");
                    case >= HttpStatusCode.InternalServerError:
                        if (++porFalla > ReintentosPorFalla)
                            throw new TiendaNubeException(TipoErrorTiendaNube.ErrorServidor, $"Tienda Nube respondió con un error ({(int)respuesta.StatusCode}).");
                        await espera.Esperar(TimeSpan.FromSeconds(Math.Pow(2, porFalla - 1)), ct);
                        continue;
                    default:
                        throw new TiendaNubeException(TipoErrorTiendaNube.Rechazado, $"Tienda Nube rechazó la consulta ({(int)respuesta.StatusCode}).");
                }
            }
        }
    }

    /// <summary>
    /// <c>X-Ip-Allowlist: blocked</c>, con la IP de <c>X-Ip-Allowlist-Client-Ip</c>. La IP va a la pantalla: sólo se aceptan
    /// los caracteres de una dirección IPv4 o IPv6.
    /// </summary>
    public static string? IpBloqueada(HttpResponseMessage respuesta)
    {
        if (!respuesta.Headers.TryGetValues("X-Ip-Allowlist", out var estado) || !estado.Any(v => v.Trim().Equals("blocked", StringComparison.OrdinalIgnoreCase)))
            return null;
        var ip = respuesta.Headers.TryGetValues("X-Ip-Allowlist-Client-Ip", out var v) ? v.FirstOrDefault()?.Trim() : null;
        return ip is { Length: > 0 and <= 45 } && ip.All(c => char.IsAsciiHexDigit(c) || c is '.' or ':') ? ip : "desconocida (Tienda Nube no la informó)";
    }

    private static string? Texto(JsonElement e, string nombre) =>
        e.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>
/// El ritmo de los pedidos a Tienda Nube, compartido por toda la API (el límite es por tienda y aplicación). Los pedidos van
/// de a uno; si la cubeta está por llenarse, el siguiente espera a que se vacíe.
/// </summary>
public class EsperaTiendaNube
{
    /// <summary>Cuántos lugares de la cubeta se dejan libres (para el panel y los webhooks).</summary>
    public const int Margen = 5;
    public static readonly TimeSpan EsperaMaxima = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim turno = new(1, 1);
    private TimeSpan? proxima;

    public async Task AntesDePedir(CancellationToken ct)
    {
        await turno.WaitAsync(ct);
        try
        {
            if (proxima is { } espera) { proxima = null; await Esperar(espera, ct); }
        }
        finally { turno.Release(); }
    }

    /// <summary>Lee los encabezados del límite. Devuelve cuánto falta para que la cubeta se vacíe, si lo dice.</summary>
    public TimeSpan? DespuesDeResponder(HttpResponseMessage respuesta)
    {
        static double? Leer(HttpResponseMessage r, string nombre) =>
            r.Headers.TryGetValues(nombre, out var v) && double.TryParse(v.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
        var restantes = Leer(respuesta, "x-rate-limit-remaining");
        var vaciar = Leer(respuesta, "x-rate-limit-reset") is { } ms ? TimeSpan.FromMilliseconds(Math.Clamp(ms, 0, EsperaMaxima.TotalMilliseconds)) : (TimeSpan?)null;
        // Cada lugar se libera en medio segundo (2 por segundo): con poco margen, se espera a recuperar algunos.
        if (restantes is { } r && r <= Margen) proxima = vaciar is { } v ? TimeSpan.FromTicks(Math.Min(v.Ticks, TimeSpan.FromSeconds(Margen / 2.0).Ticks)) : TimeSpan.FromSeconds(1);
        return vaciar;
    }

    public virtual Task Esperar(TimeSpan cuanto, CancellationToken ct) => cuanto <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(cuanto, ct);
}
