using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>Cómo va un producto del pedido: lo que hay que sacar del estante, lo que se sacó y lo que sobra (para devolver).</summary>
public sealed record AvanceLinea(decimal Requerido, decimal Retirado)
{
    public decimal Falta => Math.Max(0, Requerido - Retirado);
    public decimal Sobra => Math.Max(0, Retirado - Requerido);
}

public static class Preparacion
{
    /// <summary>Lo retirado por cada línea: los retiros suman y lo devuelto (o deshecho) resta.</summary>
    public static async Task<Dictionary<Guid, decimal>> Retirado(AppDbContext db, IReadOnlyCollection<Guid> lineas, CancellationToken ct)
    {
        var ids = lineas.ToList();
        var filas = await db.Movimientos.AsNoTracking().Where(m => m.LineaPedidoId != null && ids.Contains(m.LineaPedidoId.Value))
            .GroupBy(m => m.LineaPedidoId!.Value)
            .Select(g => new
            {
                Linea = g.Key,
                Neto = g.Sum(m => m.DesdeId != null && m.HaciaId == null ? m.Cantidad : m.HaciaId != null && m.DesdeId == null ? -m.Cantidad : 0),
            }).ToListAsync(ct);
        return filas.ToDictionary(f => f.Linea, f => f.Neto);
    }

    /// <summary>
    /// Lo que hay que sacar del estante. Nada si el pedido se anuló, si la línea ya no está, si se decidió que no se arma o si
    /// el artículo no se guarda en el depósito (envíos, servicios). Sin emparejar o kit, cuenta: hasta resolverlo, no está armado.
    /// </summary>
    public static decimal Requerido(Pedido p, LineaPedido l, IReadOnlyDictionary<Guid, Articulo> articulos) =>
        p.Cancelado || !l.Vigente || l.Estado == EstadoLinea.NoSeArma ||
        l.ArticuloId is { } a && articulos.TryGetValue(a, out var art) && art.NoSeGuarda ? 0 : l.Cantidad;

    public static async Task<Dictionary<Guid, AvanceLinea>> Avance(AppDbContext db, Pedido p, CancellationToken ct)
    {
        var retirado = await Retirado(db, p.Lineas.Select(l => l.Id).ToList(), ct);
        var articulos = await Articulos(db, p.Lineas, ct);
        return p.Lineas.ToDictionary(l => l.Id, l => new AvanceLinea(Requerido(p, l, articulos), retirado.GetValueOrDefault(l.Id)));
    }

    public static async Task<Dictionary<Guid, Articulo>> Articulos(AppDbContext db, IEnumerable<LineaPedido> lineas, CancellationToken ct)
    {
        var ids = lineas.Where(l => l.ArticuloId is not null).Select(l => l.ArticuloId!.Value).Distinct().ToList();
        return await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
    }

    /// <summary>Todo resuelto y retirado: no falta emparejar nada ni sacar nada del estante.</summary>
    public static bool Completo(Pedido p, IReadOnlyDictionary<Guid, AvanceLinea> avance) =>
        p.Lineas.All(l => avance[l.Id].Falta == 0 && (avance[l.Id].Requerido == 0 || l.Estado == EstadoLinea.Emparejada));

    /// <summary>Hay algo retirado de más: el pedido cambió o se anuló después de sacarlo del estante.</summary>
    public static bool HayQueDevolver(IReadOnlyDictionary<Guid, AvanceLinea> avance) => avance.Values.Any(a => a.Sobra > 0);
}
