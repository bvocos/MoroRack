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
    /// <summary>
    /// Lo retirado por cada línea: los retiros suman y lo devuelto (o deshecho) resta, más lo que salió del local (de la línea
    /// tal como está en memoria, aunque todavía no se haya guardado).
    /// </summary>
    public static async Task<Dictionary<Guid, decimal>> Retirado(AppDbContext db, IReadOnlyCollection<LineaPedido> lineas, CancellationToken ct)
    {
        var ids = lineas.Select(l => l.Id).ToList();
        var filas = await db.Movimientos.AsNoTracking().Where(m => m.LineaPedidoId != null && ids.Contains(m.LineaPedidoId.Value))
            .GroupBy(m => m.LineaPedidoId!.Value)
            .Select(g => new
            {
                Linea = g.Key,
                Neto = g.Sum(m => m.DesdeId != null && m.HaciaId == null ? m.Cantidad : m.HaciaId != null && m.DesdeId == null ? -m.Cantidad : 0),
            }).ToListAsync(ct);
        var neto = filas.ToDictionary(f => f.Linea, f => f.Neto);
        foreach (var l in lineas.Where(l => l.DelLocal != 0)) neto[l.Id] = neto.GetValueOrDefault(l.Id) + l.DelLocal;
        return neto;
    }

    public const string SalioDelLocal = "Salió del local";
    public const string VolvioAlLocal = "Volvió al local";
    public const string DeshizoDelLocal = "Deshizo la salida del local";

    /// <summary>
    /// Lo que hay que sacar del estante. Nada si el pedido se anuló, si la línea ya no está, si se decidió que no se arma o si
    /// el artículo no se guarda en el depósito (envíos, servicios). Sin emparejar o kit, cuenta: hasta resolverlo, no está armado.
    /// </summary>
    public static decimal Requerido(Pedido p, LineaPedido l, IReadOnlyDictionary<Guid, Articulo> articulos) =>
        p.Cancelado || !l.Vigente || l.Estado == EstadoLinea.NoSeArma ||
        l.ArticuloId is { } a && articulos.TryGetValue(a, out var art) && art.NoSeGuarda ? 0 : l.Cantidad;

    public static async Task<Dictionary<Guid, AvanceLinea>> Avance(AppDbContext db, Pedido p, CancellationToken ct)
    {
        var retirado = await Retirado(db, p.Lineas, ct);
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

    /// <summary>Los pedidos sin armar que tienen alguno de estos artículos (también los que salieron sin registrar).</summary>
    public static Task<List<Pedido>> AbiertosCon(AppDbContext db, IReadOnlyCollection<Guid> articulos, CancellationToken ct) =>
        db.Pedidos.Include(p => p.Lineas)
            .Where(p => (p.Estado == EstadoPedido.PorPreparar || p.Estado == EstadoPedido.Armando || p.SalioSinRegistrar) && !p.Cancelado
                && p.Lineas.Any(l => l.ArticuloId != null && articulos.Contains(l.ArticuloId.Value)))
            .ToListAsync(ct);

    /// <summary>
    /// Vuelve a mirar pedidos sin armar después de un cambio que no es un retiro: «no sale del depósito», «no se guarda en el
    /// depósito» (de a uno o de a varios), una devolución o un cambio en Tienda Nube. Si ya no queda nada por sacar y hubo
    /// retiros (del depósito o del local), pasa a Armado, con quien hizo el último retiro como quien lo armó (no quien hizo el
    /// cambio), y queda en la auditoría. Si nunca hubo nada para sacar, no se toca: queda «nada para preparar» y lo cierra una
    /// persona. Si había salido sin registrar y ya no queda nada por registrar, queda despachado.
    /// </summary>
    /// <param name="quien">Quién hizo el cambio, para la auditoría («Tienda Nube» si vino de ahí).</param>
    public static async Task Destrabar(AppDbContext db, IEnumerable<Pedido> pedidos, Guid? quienId, string quien, string motivo, CancellationToken ct)
    {
        foreach (var p in pedidos)
        {
            if (p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando) && !p.SalioSinRegistrar || p.Cancelado) continue;
            var avance = await Avance(db, p, ct);
            if (!Completo(p, avance) || HayQueDevolver(avance)) continue;
            var ultimo = await UltimoRetiro(db, p, ct);
            var ahora = DateTimeOffset.UtcNow;
            if (p.SalioSinRegistrar)
            {
                // Ya salió de la tienda y no queda nada por registrar: queda despachado.
                if (ultimo is not null) (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (ultimo.Value.Id, ultimo.Value.Nombre, ahora);
                (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
                YaSalio(p, quien, ahora);
                Auditar(db, p, quienId, quien, "Salida registrada sin más retiros", new { motivo, armadoPor = ultimo?.Nombre });
                continue;
            }
            if (ultimo is null) continue;
            (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (ultimo.Value.Id, ultimo.Value.Nombre, ahora);
            (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
            p.Estado = EstadoPedido.Armado;
            Auditar(db, p, quienId, quien, "Armado sin más retiros", new { motivo, armadoPor = ultimo.Value.Nombre });
        }
    }

    /// <summary>
    /// Ya quedó registrado de dónde salió lo que faltaba: queda despachado sin la marca. Si Tienda Nube ya lo había pasado a
    /// despachado, se conservan la fecha y quién (Tienda Nube).
    /// </summary>
    public static void YaSalio(Pedido p, string quien, DateTimeOffset ahora)
    {
        if (p.Estado != EstadoPedido.Despachado) (p.DespachadoEn, p.DespachadoPor) = (ahora, quien);
        (p.Estado, p.SalioSinRegistrar) = (EstadoPedido.Despachado, false);
        p.DespachadoEn ??= ahora;
        p.DespachadoPor ??= quien;
    }

    private static void Auditar(AppDbContext db, Pedido p, Guid? quienId, string quien, string accion, object detalle) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            FechaHora = DateTimeOffset.UtcNow, UsuarioId = quienId, Usuario = quien, Accion = accion,
            Entidad = "Pedido", EntidadId = p.Id.ToString(), Descripcion = $"Pedido {p.Numero}",
            DetalleJson = JsonSerializer.Serialize(detalle),
        });

    /// <summary>Quién hizo el último retiro del pedido: del depósito (un movimiento) o del local (la auditoría de la línea).</summary>
    private static async Task<(Guid? Id, string Nombre)?> UltimoRetiro(AppDbContext db, Pedido p, CancellationToken ct)
    {
        var ids = p.Lineas.Select(l => l.Id).ToList();
        var deposito = await db.Movimientos.AsNoTracking()
            .Where(m => m.LineaPedidoId != null && ids.Contains(m.LineaPedidoId.Value) && m.DesdeId != null && m.HaciaId == null)
            .OrderByDescending(m => m.Id).Select(m => new { m.UsuarioId, m.Usuario, m.FechaHora }).FirstOrDefaultAsync(ct);
        var textos = ids.Select(i => i.ToString()).ToList();
        var local = p.Lineas.Any(l => l.DelLocal > 0)
            ? await db.RegistrosAuditoria.AsNoTracking().Where(r => r.Entidad == "LineaPedido" && textos.Contains(r.EntidadId) && r.Accion == SalioDelLocal)
                .OrderByDescending(r => r.Id).Select(r => new { r.UsuarioId, r.Usuario, r.FechaHora }).FirstOrDefaultAsync(ct)
            : null;
        if (local is not null && (deposito is null || local.FechaHora > deposito.FechaHora)) return (local.UsuarioId, local.Usuario);
        return deposito is null ? null : (deposito.UsuarioId, deposito.Usuario);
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
