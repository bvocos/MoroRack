using Api.Features.Pedidos;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

/// <summary>
/// Lo que dice Dux de un artículo contra lo ubicado en el depósito. Nada de esto se guarda: sale de Dux, de los pedidos y de
/// sumar movimientos.
/// </summary>
/// <param name="Dux">Disponible según Dux. Null: Dux no informa stock.</param>
/// <param name="Pendiente">Lo pagado que todavía no salió del estante: Dux ya lo descontó, pero sigue en el depósito o en el local.</param>
public sealed record Existencia(decimal? Dux, decimal Pendiente, decimal Ubicado, bool EnLocal, bool NoSeGuarda)
{
    /// <summary>Lo que tendría que haber entre el depósito y el local.</summary>
    public decimal? Esperado => Dux is { } d ? d + Pendiente : null;
    public decimal? Diferencia => Esperado is { } e ? e - Ubicado : null;

    /// <summary>Lo que falta guardar en el depósito. Cero para lo que está en el local o no se guarda.</summary>
    public decimal Falta => !EnLocal && !NoSeGuarda && Diferencia > 0 ? Diferencia.Value : 0;

    /// <summary>Lo que está en el local, calculado. Null si no está marcado Local o si Dux no informa stock (sin dato).</summary>
    public decimal? Local => EnLocal && Diferencia is { } d ? Math.Max(0, d) : null;

    /// <summary>Lo ubicado de más según Dux.</summary>
    public decimal Sobrante => Diferencia < 0 ? -Diferencia.Value : 0;

    /// <summary>Lo que se muestra como «Local: 4 (según Dux)». Null si el artículo no está marcado Local.</summary>
    public object? DatosLocal() => EnLocal ? new { cantidad = Local, sobrante = Sobrante, sinDato = Dux is null } : null;
}

public static class Existencias
{
    /// <summary>Lo ubicado de cada artículo, en todo el depósito. Sólo los que tienen algún movimiento.</summary>
    public static Task<Dictionary<Guid, decimal>> Ubicado(AppDbContext db, IReadOnlyCollection<Guid>? articulos, CancellationToken ct)
    {
        var movimientos = db.Movimientos.AsNoTracking();
        if (articulos is not null) movimientos = movimientos.Where(m => articulos.Contains(m.ArticuloId));
        return movimientos.GroupBy(m => m.ArticuloId)
            .Select(g => new { g.Key, Cantidad = g.Sum(m => m.HaciaId != null ? m.Cantidad : 0) - g.Sum(m => m.DesdeId != null ? m.Cantidad : 0) })
            .ToDictionaryAsync(x => x.Key, x => x.Cantidad, ct);
    }

    /// <summary>Las existencias de los artículos pedidos (null: todos). Lo pagado sin retirar se lee una vez para todos.</summary>
    public static async Task<Dictionary<Guid, Existencia>> De(AppDbContext db, IEnumerable<Articulo> articulos, CancellationToken ct, bool todos = false)
    {
        var lista = articulos.ToList();
        var ids = lista.Select(a => a.Id).ToList();
        var ubicado = await Ubicado(db, todos ? null : ids, ct);
        var pendiente = await Comparacion.Pendiente(db, ct);
        return lista.ToDictionary(a => a.Id, a => new Existencia(a.Stock, pendiente.GetValueOrDefault(a.Id), ubicado.GetValueOrDefault(a.Id), a.EnLocal, a.NoSeGuarda));
    }

    public static async Task<Existencia> De(AppDbContext db, Articulo a, CancellationToken ct) => (await De(db, [a], ct))[a.Id];
}
