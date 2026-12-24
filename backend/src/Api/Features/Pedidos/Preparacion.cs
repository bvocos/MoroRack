using System.Text.Json;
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

    /// <summary>Los pedidos sin armar que tienen alguno de estos artículos.</summary>
    public static Task<List<Pedido>> AbiertosCon(AppDbContext db, IReadOnlyCollection<Guid> articulos, CancellationToken ct) =>
        db.Pedidos.Include(p => p.Lineas)
            .Where(p => (p.Estado == EstadoPedido.PorPreparar || p.Estado == EstadoPedido.Armando) && !p.Cancelado && !p.SalioSinRegistrar
                && p.Lineas.Any(l => l.ArticuloId != null && articulos.Contains(l.ArticuloId.Value)))
            .ToListAsync(ct);

    /// <summary>
    /// Vuelve a mirar pedidos sin armar después de un cambio que no es un retiro: «no sale del depósito», «no se guarda en el
    /// depósito» (de a uno o de a varios) o un cambio en Tienda Nube. Si ya no queda nada por sacar y hubo retiros, pasa a
    /// Armado, con quien hizo el último retiro como quien lo armó (no quien hizo el cambio), y queda en la auditoría. Si nunca
    /// hubo nada para sacar, no se toca: queda «nada para preparar» y lo cierra una persona.
    /// </summary>
    /// <param name="quien">Quién hizo el cambio, para la auditoría («Tienda Nube» si vino de ahí).</param>
    public static async Task Destrabar(AppDbContext db, IEnumerable<Pedido> pedidos, Guid? quienId, string quien, string motivo, CancellationToken ct)
    {
        foreach (var p in pedidos)
        {
            if (p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando) || p.Cancelado || p.SalioSinRegistrar) continue;
            var avance = await Avance(db, p, ct);
            if (!Completo(p, avance) || HayQueDevolver(avance)) continue;
            var ids = p.Lineas.Select(l => l.Id).ToList();
            var ultimo = await db.Movimientos.AsNoTracking()
                .Where(m => m.LineaPedidoId != null && ids.Contains(m.LineaPedidoId.Value) && m.DesdeId != null && m.HaciaId == null)
                .OrderByDescending(m => m.Id).Select(m => new { m.UsuarioId, m.Usuario }).FirstOrDefaultAsync(ct);
            if (ultimo is null) continue;
            (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (ultimo.UsuarioId, ultimo.Usuario, DateTimeOffset.UtcNow);
            (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
            p.Estado = EstadoPedido.Armado;
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = DateTimeOffset.UtcNow, UsuarioId = quienId, Usuario = quien, Accion = "Armado sin más retiros",
                Entidad = "Pedido", EntidadId = p.Id.ToString(), Descripcion = $"Pedido {p.Numero}",
                DetalleJson = JsonSerializer.Serialize(new { motivo, armadoPor = ultimo.Usuario }),
            });
        }
    }

    /// <summary>
    /// No hay nada que sacar del estante y nunca se sacó nada (por ejemplo, un pedido que sólo tiene el envío): no pasa solo
    /// a Armado, lo cierra una persona.
    /// </summary>
    public static async Task<bool> NadaParaPreparar(AppDbContext db, Pedido p, IReadOnlyDictionary<Guid, AvanceLinea> avance, CancellationToken ct)
    {
        if (p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando) || p.Cancelado || p.SalioSinRegistrar) return false;
        if (!Completo(p, avance) || avance.Values.Any(a => a.Retirado != 0)) return false;
        var ids = p.Lineas.Select(l => l.Id).ToList();
        return !await db.Movimientos.AnyAsync(m => m.LineaPedidoId != null && ids.Contains(m.LineaPedidoId.Value), ct);
    }

    /// <summary>Hay algo retirado de más: el pedido cambió o se anuló después de sacarlo del estante.</summary>
    public static bool HayQueDevolver(IReadOnlyDictionary<Guid, AvanceLinea> avance) => avance.Values.Any(a => a.Sobra > 0);
}
