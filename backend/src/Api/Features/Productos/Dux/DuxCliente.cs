using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Api.Features.Productos.Dux;

/// <summary>Todas las páginas de un listado, con el <c>id_solicitud</c> de cada pedido (para el log y para soporte de Dux).</summary>
public sealed record DuxListado<T>(List<T> Datos, List<string> IdsSolicitud);

public enum TipoErrorDux { NoAutorizado, Prohibido, Validacion, LimiteAgotado, ErrorServidor, SinConexion, RespuestaInvalida }

public sealed class DuxException(TipoErrorDux tipo, string mensaje, string? idSolicitud = null, string? codigo = null) : Exception(mensaje)
{
    public TipoErrorDux Tipo { get; } = tipo;
    public string? IdSolicitud { get; } = idSolicitud;
    public string? Codigo { get; } = codigo;
}

/// <summary>
/// Cliente de la API v2 de Dux. Respeta el límite de pedidos (5 por segundo por token según la documentación, leído
/// de <c>X-RateLimit-*</c>): espacia los pedidos, ante un 429 espera <c>Retry-After</c> y reintenta (con tope), reintenta
/// errores 5xx y de red, y corta enseguida ante 401/403. El token va en cada llamada porque "Probar conexión" puede
/// usar uno distinto del guardado.
/// </summary>
public sealed partial class DuxCliente(HttpClient http, EsperaDux espera, ILogger<DuxCliente> log)
{
    public const string UrlBasePorDefecto = "https://erp.duxsoftware.com.ar/WSERP/rest/services/";
    public const int LimiteMaximo = 50;
    public const int ReintentosPorLimite = 5;
    public const int ReintentosPorFalla = 3;
    /// <summary>Tope de páginas por listado: si Dux insistiera con <c>hay_mas</c>, la corrida no queda en un bucle.</summary>
    public const int PaginasMaximas = 5000;



    public async Task<DuxListado<DuxEmpresa>> Empresas(string token, CancellationToken ct) =>
        Traducir(await Todo(token, "v2/empresas", [], ct), TraductorDux.Empresa);

    public async Task<DuxListado<DuxSucursal>> Sucursales(string token, long? idEmpresa, CancellationToken ct) =>
        Traducir(await Todo(token, "v2/sucursales", [("id_empresa", idEmpresa?.ToString(CultureInfo.InvariantCulture))], ct), TraductorDux.Sucursal);

    public async Task<DuxListado<DuxListaPrecio>> ListasPrecio(string token, CancellationToken ct) =>
        Traducir(await Todo(token, "v2/listas-precio-venta", [], ct), TraductorDux.ListaPrecio);

    public async Task<DuxListado<DuxDeposito>> Depositos(string token, CancellationToken ct) =>
        Traducir(await Todo(token, "v2/depositos", [], ct), TraductorDux.Deposito);

    private static DuxListado<T> Traducir<T>(DuxListado<JsonElement> crudo, Func<JsonElement, T?> traducir) where T : class =>
        new(crudo.Datos.Select(traducir).OfType<T>().ToList(), crudo.IdsSolicitud);

    /// <summary>
    /// Ítems tal cual los manda Dux (los traduce <see cref="TraductorDux.Item"/>) con el precio de la lista y el stock del
    /// depósito pedidos. <paramref name="habilitados"/> false trae sólo los deshabilitados (sin el parámetro, Dux devuelve
    /// sólo los habilitados).
    /// </summary>
    public Task<DuxListado<JsonElement>> Items(string token, long? idListaPrecio, long? idDeposito, bool habilitados, DateOnly? actualizadosDesde,
        CancellationToken ct, int? maximo = null) =>
        Todo(token, "v2/items", ParametrosItems(idListaPrecio, idDeposito, habilitados, actualizadosDesde), ct, maximo);

    public static List<(string Clave, string? Valor)> ParametrosItems(long? idListaPrecio, long? idDeposito, bool? habilitados = true,
        DateOnly? actualizadosDesde = null, string? codItem = null) =>
    [
        ("id_lista_precio", idListaPrecio?.ToString(CultureInfo.InvariantCulture)),
        ("id_deposito", idDeposito?.ToString(CultureInfo.InvariantCulture)),
        ("habilitado", habilitados is { } h ? (h ? "true" : "false") : null),
        ("fecha_ult_actualizacion", actualizadosDesde?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        ("cod_item", codItem),
    ];

    /// <summary>
    /// Una página tal cual la manda Dux (sin mapear), con los encabezados de límite de pedidos. Sólo para el diagnóstico:
    /// sirve para comparar la respuesta real con lo que espera el mapeo.
    /// </summary>
    public async Task<(JsonElement Cuerpo, Dictionary<string, string> Encabezados)> PaginaCruda(string token, string ruta,
        IEnumerable<(string Clave, string? Valor)> parametros, int offset, int limite, CancellationToken ct)
    {
        var encabezados = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cuerpo = await Pedir(token, $"{ruta}?{Consulta(parametros, offset, limite)}", ct, r =>
        {
            foreach (var (nombre, valores) in r.Headers)
                if (nombre.StartsWith("X-RateLimit", StringComparison.OrdinalIgnoreCase) || nombre.Equals("Retry-After", StringComparison.OrdinalIgnoreCase))
                    encabezados[nombre] = string.Join(", ", valores);
        });
        return (cuerpo, encabezados);
    }

    private static string Consulta(IEnumerable<(string Clave, string? Valor)> parametros, int offset, int limite) =>
        string.Join("&", parametros.Where(p => !string.IsNullOrEmpty(p.Valor))
            .Append(("offset", offset.ToString(CultureInfo.InvariantCulture)))
            .Append(("limit", limite.ToString(CultureInfo.InvariantCulture)))
            .Select(p => $"{p.Item1}={Uri.EscapeDataString(p.Item2!)}"));

    /// <summary>Recorre todas las páginas. Si una falla (después de los reintentos), lanza: nunca devuelve un listado parcial.</summary>
    public async Task<DuxListado<JsonElement>> Todo(string token, string ruta, IEnumerable<(string Clave, string? Valor)> parametros, CancellationToken ct,
        int? maximo = null)
    {
        var filtros = parametros.ToList();
        var datos = new List<JsonElement>();
        var ids = new List<string>();
        var limite = maximo is { } m ? Math.Clamp(m, 1, LimiteMaximo) : LimiteMaximo;
        for (int pagina = 0, offset = 0; ; pagina++, offset += limite)
        {
            if (pagina >= PaginasMaximas)
                throw new DuxException(TipoErrorDux.RespuestaInvalida, $"Dux devolvió más de {PaginasMaximas} páginas en {ruta}; se cortó la lectura.");
            var respuesta = await Pedir(token, $"{ruta}?{Consulta(filtros, offset, limite)}", ct);
            var idSolicitud = TraductorDux.IdSolicitud(respuesta);
            if (idSolicitud is not null) ids.Add(idSolicitud);
            var lote = TraductorDux.Datos(respuesta);
            datos.AddRange(lote);
            if (maximo is { } tope && datos.Count >= tope) return new(datos.Take(tope).ToList(), ids);
            if (!TraductorDux.HayMas(respuesta)) return new(datos, ids);
            if (lote.Count == 0)
                throw new DuxException(TipoErrorDux.RespuestaInvalida,
                    $"Dux indicó que había más resultados en {ruta} pero devolvió una página vacía (offset {offset}).", idSolicitud);
        }
    }

    /// <summary>Un pedido con reintentos; devuelve el cuerpo JSON (una copia independiente del documento).</summary>
    private async Task<JsonElement> Pedir(string token, string rutaYConsulta, CancellationToken ct, Action<HttpResponseMessage>? alResponder = null)
    {
        var porLimite = 0;
        var porFalla = 0;
        while (true)
        {
            await espera.AntesDePedir(ct);
            using var pedido = new HttpRequestMessage(HttpMethod.Get, rutaYConsulta);
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            pedido.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpResponseMessage respuesta;
            try
            {
                respuesta = await http.SendAsync(pedido, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
            {
                if (++porFalla > ReintentosPorFalla)
                    throw new DuxException(TipoErrorDux.SinConexion, $"No se pudo conectar con Dux ({ex.Message}).");
                log.LogWarning("Dux sin respuesta en {Ruta}; reintento {Intento}.", rutaYConsulta, porFalla);
                await espera.Esperar(Retroceso(porFalla), ct);
                continue;
            }

            using (respuesta)
            {
                espera.DespuesDeResponder(respuesta.Headers);
                alResponder?.Invoke(respuesta);
                var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
                if (respuesta.IsSuccessStatusCode)
                {
                    try
                    {
                        using var documento = JsonDocument.Parse(cuerpo);
                        if (documento.RootElement.ValueKind != JsonValueKind.Object)
                            throw new DuxException(TipoErrorDux.RespuestaInvalida, "Dux devolvió una respuesta que no es un objeto JSON.");
                        return documento.RootElement.Clone();
                    }
                    catch (JsonException ex)
                    {
                        throw new DuxException(TipoErrorDux.RespuestaInvalida, $"Dux devolvió una respuesta que no se pudo leer ({ex.Message}).");
                    }
                }

                var error = TraductorDux.Error(cuerpo);
                var idSolicitud = error?.IdSolicitud;
                switch (respuesta.StatusCode)
                {
                    case HttpStatusCode.TooManyRequests:
                        if (++porLimite > ReintentosPorLimite)
                            throw new DuxException(TipoErrorDux.LimiteAgotado,
                                $"Dux siguió limitando los pedidos después de {ReintentosPorLimite} reintentos.", idSolicitud, error?.Codigo);
                        var esperar = EsperaPorLimite(respuesta, error);
                        // Es lo normal al leer muchas páginas: el resumen de la corrida ya dice cuánto tardó.
                        log.LogDebug("Dux pidió esperar {Segundos} s (429) en {Ruta}.", esperar.TotalSeconds, rutaYConsulta);
                        await espera.Esperar(esperar, ct);
                        continue;
                    case HttpStatusCode.Unauthorized:
                        throw new DuxException(TipoErrorDux.NoAutorizado, "Dux rechazó el token: revisalo o generá uno nuevo.", idSolicitud, error?.Codigo);
                    case HttpStatusCode.Forbidden:
                        throw new DuxException(TipoErrorDux.Prohibido, "El token de Dux no tiene permiso para esta consulta.", idSolicitud, error?.Codigo);
                    case >= HttpStatusCode.InternalServerError:
                        if (++porFalla > ReintentosPorFalla)
                            throw new DuxException(TipoErrorDux.ErrorServidor,
                                $"Dux respondió con un error ({(int)respuesta.StatusCode}){Detalle(error)}.", idSolicitud, error?.Codigo);
                        log.LogWarning("Dux respondió {Estado} en {Ruta}; reintento {Intento}.", (int)respuesta.StatusCode, rutaYConsulta, porFalla);
                        await espera.Esperar(Retroceso(porFalla), ct);
                        continue;
                    default:
                        throw new DuxException(TipoErrorDux.Validacion,
                            $"Dux rechazó la consulta ({(int)respuesta.StatusCode}){Detalle(error)}.", idSolicitud, error?.Codigo);
                }
            }
        }
    }

    private static string Detalle(DuxErrorLeido? error) => error?.Mensaje is { Length: > 0 } m ? $": {m}" : "";

    private static TimeSpan Retroceso(int intento) => TimeSpan.FromSeconds(Math.Pow(2, intento - 1));

    /// <summary>Lo que indica <c>Retry-After</c>, o <c>reintentar_en_segundos</c> del cuerpo; 1 segundo si no dice nada (máximo 60).</summary>
    internal static TimeSpan EsperaPorLimite(HttpResponseMessage respuesta, DuxErrorLeido? error)
    {
        var retry = respuesta.Headers.RetryAfter;
        var segundos = retry?.Delta?.TotalSeconds
                       ?? (retry?.Date is { } fecha ? (fecha - DateTimeOffset.UtcNow).TotalSeconds : (double?)null)
                       ?? error?.ReintentarEnSegundos
                       ?? 1;
        return TimeSpan.FromSeconds(Math.Clamp(segundos, 0, 60));
    }
}

/// <summary>
/// Ritmo de los pedidos a Dux, compartido por todos los clientes (el límite es por token): un pedido cada 200 ms como
/// recomienda la documentación y, si <c>X-RateLimit-Remaining</c> llega a 0, hasta <c>X-RateLimit-Reset</c>.
/// Las pruebas reemplazan <see cref="Esperar"/> para no esperar de verdad.
/// </summary>
public class EsperaDux(TimeProvider tiempo)
{
    public static readonly TimeSpan Espaciado = TimeSpan.FromMilliseconds(200);
    private readonly SemaphoreSlim turno = new(1, 1);
    private readonly object cerrojo = new();
    private DateTimeOffset siguiente = DateTimeOffset.MinValue;

    public virtual Task Esperar(TimeSpan duracion, CancellationToken ct) =>
        duracion <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(duracion, tiempo, ct);

    internal async Task AntesDePedir(CancellationToken ct)
    {
        await turno.WaitAsync(ct);
        try
        {
            DateTimeOffset objetivo;
            lock (cerrojo) objetivo = siguiente;
            var ahora = tiempo.GetUtcNow();
            if (objetivo > ahora) await Esperar(objetivo - ahora, ct);
            var proximo = tiempo.GetUtcNow() + Espaciado;
            lock (cerrojo) if (proximo > siguiente) siguiente = proximo;
        }
        finally { turno.Release(); }
    }

    internal void DespuesDeResponder(HttpResponseHeaders headers)
    {
        if (Entero(headers, "X-RateLimit-Remaining") is not 0 || Entero(headers, "X-RateLimit-Reset") is not { } reset) return;
        var renovacion = DateTimeOffset.FromUnixTimeSeconds(reset);
        // Un reloj de Dux muy adelantado no puede frenar la corrida más de un minuto.
        var tope = tiempo.GetUtcNow() + TimeSpan.FromMinutes(1);
        var hasta = renovacion < tope ? renovacion : tope;
        lock (cerrojo) if (hasta > siguiente) siguiente = hasta;
    }

    private static long? Entero(HttpResponseHeaders headers, string nombre) =>
        headers.TryGetValues(nombre, out var valores) && long.TryParse(valores.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n : null;
}
