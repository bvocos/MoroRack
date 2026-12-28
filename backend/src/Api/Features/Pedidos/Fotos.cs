using System.Text.Json;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record ResumenFotos(int Consultas, int Productos);

/// <summary>
/// Las fotos de los productos, leídas de Tienda Nube (sólo lectura). Se guarda sólo la dirección de la imagen, que queda en
/// Tienda Nube, y se actualiza una vez por día: de a 30 productos por consulta y pocas consultas por vuelta, con la misma
/// espera por el límite que el resto de las lecturas.
/// </summary>
public sealed class FotosTiendaNube(AppDbContext db, ClienteTiendaNube cliente, SecretosTiendaNube secretos, IConfiguration configuracion,
    ILogger<FotosTiendaNube> log)
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromDays(1);
    /// <summary>Consultas por vuelta (cada una trae hasta 30 productos). <c>TiendaNube:ConsultasDeFotosPorVuelta</c>.</summary>
    public int ConsultasPorVuelta => Math.Max(1, configuracion.GetValue("TiendaNube:ConsultasDeFotosPorVuelta", 10));

    /// <summary>Primero los productos de los pedidos que todavía no tienen foto leída; después los leídos hace más de un día.</summary>
    public async Task<ResumenFotos> Actualizar(CancellationToken ct)
    {
        var conexion = await db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        if (conexion is not { Activa: true, IdTienda: { } tienda } || secretos.Token(conexion) is not { } token) return new(0, 0);
        var tope = ConsultasPorVuelta * ClienteTiendaNube.ProductosPorConsulta;
        var vencida = DateTimeOffset.UtcNow - Vigencia;
        var productos = db.LineasPedido.Where(l => l.IdProducto != null).Select(l => l.IdProducto!.Value).Distinct();
        var pendientes = await productos.Where(p => !db.FotosTiendaNube.Any(f => f.IdProducto == p && f.IdVariante == 0))
            .OrderBy(p => p).Take(tope).ToListAsync(ct);
        if (pendientes.Count < tope)
            pendientes.AddRange(await db.FotosTiendaNube.Where(f => f.IdVariante == 0 && f.ActualizadaEn < vencida && productos.Contains(f.IdProducto))
                .OrderBy(f => f.ActualizadaEn).Select(f => f.IdProducto).Take(tope - pendientes.Count).ToListAsync(ct));
        var consultas = 0;
        foreach (var lote in pendientes.Chunk(ClienteTiendaNube.ProductosPorConsulta))
        {
            var leidos = await cliente.Productos(tienda, token, lote, ct);
            consultas++;
            await Guardar(lote, leidos, ct);
        }
        if (pendientes.Count > 0) log.LogInformation("Fotos de Tienda Nube: {Productos} productos en {Consultas} consultas.", pendientes.Count, consultas);
        return new(consultas, pendientes.Count);
    }

    private async Task Guardar(IReadOnlyCollection<long> lote, JsonElement leidos, CancellationToken ct)
    {
        var porProducto = new Dictionary<long, JsonElement>();
        if (leidos.ValueKind == JsonValueKind.Array)
            foreach (var p in leidos.EnumerateArray())
                if (p.ValueKind == JsonValueKind.Object && LectorTiendaNube.Numero(p, "id") is { } id) porProducto[id] = p;
        var ahora = DateTimeOffset.UtcNow;
        var existentes = (await db.FotosTiendaNube.Where(f => lote.Contains(f.IdProducto)).ToListAsync(ct)).ToDictionary(f => (f.IdProducto, f.IdVariante));
        foreach (var id in lote)
        {
            // Un producto que Tienda Nube ya no devuelve queda sin foto (la fila se conserva, con la fecha de la lectura).
            var nuevas = porProducto.TryGetValue(id, out var p) ? Direcciones(p) : new Dictionary<long, string?> { [0] = null };
            foreach (var (clave, fila) in existentes.Where(e => e.Key.IdProducto == id && !nuevas.ContainsKey(e.Key.IdVariante)))
            {
                fila.Url = null;
                fila.ActualizadaEn = ahora;
            }
            foreach (var (variante, url) in nuevas)
            {
                if (!existentes.TryGetValue((id, variante), out var fila))
                    db.FotosTiendaNube.Add(fila = new FotoTiendaNube { IdProducto = id, IdVariante = variante });
                fila.Url = url;
                fila.ActualizadaEn = ahora;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// La foto de cada variante (<c>variants[].image_id</c>), o la principal del producto si no tiene; con la clave 0, la
    /// principal (la de menor <c>position</c>).
    /// </summary>
    public static Dictionary<long, string?> Direcciones(JsonElement producto)
    {
        var imagenes = new Dictionary<long, string>();
        string? principal = null;
        var mejor = long.MaxValue;
        if (producto.TryGetProperty("images", out var lista) && lista.ValueKind == JsonValueKind.Array)
            foreach (var i in lista.EnumerateArray())
            {
                if (i.ValueKind != JsonValueKind.Object || Valida(LectorTiendaNube.Texto(i, "src")) is not { } src) continue;
                if (LectorTiendaNube.Numero(i, "id") is { } idImagen) imagenes[idImagen] = src;
                var posicion = LectorTiendaNube.Numero(i, "position") ?? long.MaxValue - 1;
                if (principal is null || posicion < mejor) (principal, mejor) = (src, posicion);
            }
        var resultado = new Dictionary<long, string?> { [0] = principal };
        if (producto.TryGetProperty("variants", out var variantes) && variantes.ValueKind == JsonValueKind.Array)
            foreach (var v in variantes.EnumerateArray())
                if (v.ValueKind == JsonValueKind.Object && LectorTiendaNube.Numero(v, "id") is { } idVariante)
                    resultado[idVariante] = LectorTiendaNube.Numero(v, "image_id") is { } img && imagenes.TryGetValue(img, out var propia) ? propia : principal;
        return resultado;
    }

    /// <summary>Sólo direcciones http o https completas (las que empiezan con «//» van con https).</summary>
    public static string? Valida(string? src)
    {
        if (string.IsNullOrWhiteSpace(src)) return null;
        src = src.Trim();
        if (src.StartsWith("//", StringComparison.Ordinal)) src = "https:" + src;
        return src.Length <= 2000 && Uri.TryCreate(src, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp) ? src : null;
    }

    /// <summary>La foto de cada línea de un pedido: la de su variante o, si no hay, la del producto.</summary>
    public static async Task<Dictionary<Guid, string>> DeLineas(AppDbContext db, Guid pedidoId, CancellationToken ct)
    {
        var lineas = await db.LineasPedido.AsNoTracking().Where(l => l.PedidoId == pedidoId && l.IdProducto != null)
            .Select(l => new { l.Id, P = l.IdProducto!.Value, V = l.IdVariante ?? 0 }).ToListAsync(ct);
        var productos = lineas.Select(l => l.P).Distinct().ToList();
        var fotos = await Fotos(db, productos, ct);
        var resultado = new Dictionary<Guid, string>();
        foreach (var l in lineas)
            if (De(fotos, l.P, l.V) is { } url) resultado[l.Id] = url;
        return resultado;
    }

    /// <summary>
    /// La foto de un artículo de Dux, por las variantes de Tienda Nube ya emparejadas con él. Si el emparejado es dudoso, ninguna:
    /// una foto equivocada es peor que nada. Dudoso es que esas variantes den fotos distintas, o que una de ellas también esté
    /// emparejada (o elegida) con otro artículo.
    /// </summary>
    public static async Task<string?> DeArticulo(AppDbContext db, Guid articuloId, CancellationToken ct)
    {
        var pares = await db.LineasPedido.AsNoTracking()
            .Where(l => l.ArticuloId == articuloId && l.Estado == EstadoLinea.Emparejada && l.IdProducto != null)
            .Select(l => new { P = l.IdProducto!.Value, V = l.IdVariante ?? 0 }).Distinct().ToListAsync(ct);
        if (pares.Count == 0) return null;
        var variantes = pares.Where(p => p.V != 0).Select(p => p.V).ToList();
        var sinVariante = pares.Where(p => p.V == 0).Select(p => p.P).ToList();
        var ajena = await db.LineasPedido.AnyAsync(l => l.Estado == EstadoLinea.Emparejada && l.ArticuloId != null && l.ArticuloId != articuloId &&
                (l.IdVariante != null && variantes.Contains(l.IdVariante.Value) || l.IdVariante == null && l.IdProducto != null && sinVariante.Contains(l.IdProducto.Value)), ct)
            || await db.EleccionesVariante.AnyAsync(e => variantes.Contains(e.IdVariante) && e.ArticuloId != articuloId, ct);
        if (ajena) return null;
        var fotos = await Fotos(db, pares.Select(p => p.P).Distinct().ToList(), ct);
        var urls = pares.Select(p => De(fotos, p.P, p.V)).Where(u => u is not null).Distinct().ToList();
        return urls.Count == 1 ? urls[0] : null;
    }

    private static async Task<Dictionary<(long, long), string?>> Fotos(AppDbContext db, List<long> productos, CancellationToken ct) =>
        await db.FotosTiendaNube.AsNoTracking().Where(f => productos.Contains(f.IdProducto)).ToDictionaryAsync(f => (f.IdProducto, f.IdVariante), f => f.Url, ct);

    private static string? De(Dictionary<(long, long), string?> fotos, long producto, long variante) =>
        (variante != 0 && fotos.TryGetValue((producto, variante), out var propia) ? propia : null)
        ?? (fotos.TryGetValue((producto, 0), out var general) ? general : null);

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var g = rutas.MapGroup("/api/fotos").WithTags("Fotos");
        g.MapGet("/pedido/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) => Results.Ok(await DeLineas(db, id, ct)))
            .RequerirPermiso("pedidos.ver");
        g.MapGet("/articulo/{id:guid}", async (Guid id, AppDbContext db, CancellationToken ct) => Results.Ok(new { url = await DeArticulo(db, id, ct) }))
            .RequerirPermiso("stock.ver");
    }
}
