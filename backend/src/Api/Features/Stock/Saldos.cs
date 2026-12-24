using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

/// <summary>Cuánto hay de un artículo en una ubicación. Nunca se guarda: es la suma de los movimientos.</summary>
public sealed record Saldo(Guid UbicacionId, Guid ArticuloId, decimal Cantidad);

public static class Saldos
{
    /// <summary>
    /// Lo que entra suma y lo que sale resta. Sólo lo que no da cero. Filtrar antes de sumar: por ubicación, por artículo, o los dos.
    /// </summary>
    public static Task<List<Saldo>> Calcular(AppDbContext db, IReadOnlyCollection<Guid>? ubicaciones = null, Guid? articulo = null, CancellationToken ct = default, Guid[]? articulos = null)
    {
        var movimientos = db.Movimientos.AsNoTracking();
        if (articulo is { } a) movimientos = movimientos.Where(m => m.ArticuloId == a);
        if (articulos is not null) movimientos = movimientos.Where(m=>articulos.Contains(m.ArticuloId));
        var entradas = movimientos.Where(m => m.HaciaId != null).Select(m => new { Ubicacion = m.HaciaId!.Value, m.ArticuloId, Cantidad = m.Cantidad });
        var salidas = movimientos.Where(m => m.DesdeId != null).Select(m => new { Ubicacion = m.DesdeId!.Value, m.ArticuloId, Cantidad = -m.Cantidad });
        if (ubicaciones is not null)
        {
            var ids = ubicaciones.ToList();
            entradas = entradas.Where(x => ids.Contains(x.Ubicacion));
            salidas = salidas.Where(x => ids.Contains(x.Ubicacion));
        }
        return entradas.Concat(salidas)
            .GroupBy(x => new { x.Ubicacion, x.ArticuloId })
            .Select(g => new { g.Key.Ubicacion, g.Key.ArticuloId, Cantidad = g.Sum(x => x.Cantidad) })
            .Where(x => x.Cantidad != 0)
            .Select(x => new Saldo(x.Ubicacion, x.ArticuloId, x.Cantidad))
            .ToListAsync(ct);
    }

    /// <summary>Las ubicaciones que tienen algo guardado (de cualquier artículo).</summary>
    public static async Task<HashSet<Guid>> Ocupadas(AppDbContext db, CancellationToken ct = default) =>
        (await Calcular(db, ct: ct)).Where(s => s.Cantidad > 0).Select(s => s.UbicacionId).ToHashSet();

    public static async Task<decimal> De(AppDbContext db, Guid ubicacion, Guid articulo, CancellationToken ct = default) =>
        (await Calcular(db, [ubicacion], articulo, ct)).SingleOrDefault()?.Cantidad ?? 0;
}
