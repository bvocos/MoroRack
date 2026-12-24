using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record ProductoPorRevisar(string? Sku, string? Variante, string Nombre, string Motivo, int Pedidos, decimal Unidades);

public sealed record ResultadoDiagnostico(
    DateTimeOffset FechaHora, int Pedidos, DateTimeOffset? Desde, DateTimeOffset? Hasta, int Lineas,
    int PorCodigo, int PorVariante, int Elegidas, int NoSeGuardan, int SinUbicar,
    List<ProductoPorRevisar> SinEmparejar, List<ProductoPorRevisar> Kits,
    int Listos, int ConProblemas, int Envio, int Retiro, int YaEmbalados, int Anulados);

/// <summary>
/// Antes de activar nada: los últimos pedidos pagados, emparejados como se emparejarían, sin guardar ningún pedido. Dice
/// qué productos no se pueden emparejar solos, cuáles son kits y cuántos pedidos quedarían listos para armar.
/// </summary>
public static class Diagnostico
{
    public const int Cantidad = 200;

    public static async Task<ResultadoDiagnostico> Hacer(AppDbContext db, ClienteTiendaNube cliente, long tienda, string token, CancellationToken ct)
    {
        var crudos = await cliente.Pedidos(tienda, token, [("payment_status", "paid")], ct, maximo: Cantidad);
        var pedidos = crudos.Select(LectorTiendaNube.Pedido).OfType<PedidoLeido>()
            .OrderByDescending(p => p.PagadoEn ?? p.CreadoEn).Take(Cantidad).ToList();
        var lineas = pedidos.SelectMany(p => p.Lineas).ToList();
        var emparejadas = await ImportadorPedidos.Emparejar(db, lineas, ct);

        var ids = emparejadas.Values.Where(e => e.ArticuloId is not null).Select(e => e.ArticuloId!.Value).Distinct().ToList();
        var noSeGuardan = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id) && a.NoSeGuarda).Select(a => a.Id).ToListAsync(ct);
        // Lo del local no está «sin ubicar»: tiene su lugar fuera del depósito.
        var delLocal = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id) && a.EnLocal).Select(a => a.Id).ToListAsync(ct);
        var ubicados = await db.Movimientos.AsNoTracking().Where(m => ids.Contains(m.ArticuloId))
            .GroupBy(m => m.ArticuloId).Where(g => g.Sum(m => m.HaciaId != null ? m.Cantidad : 0) - g.Sum(m => m.DesdeId != null ? m.Cantidad : 0) > 0)
            .Select(g => g.Key).ToListAsync(ct);

        List<ProductoPorRevisar> Agrupar(EstadoLinea estado) => pedidos
            .SelectMany(p => p.Lineas.Where(l => emparejadas[l].Estado == estado).Select(l => (p.Id, l)))
            .GroupBy(x => (x.l.Sku, Variante: x.l.Valores.Count > 0 ? string.Join(" / ", x.l.Valores) : null))
            .Select(g => new ProductoPorRevisar(g.Key.Sku, g.Key.Variante, g.First().l.Nombre, emparejadas[g.First().l].Motivo ?? "",
                g.Select(x => x.Id).Distinct().Count(), g.Sum(x => x.l.Cantidad)))
            .OrderByDescending(x => x.Pedidos).ThenBy(x => x.Sku).ToList();

        var listos = pedidos.Count(p => p.Lineas.All(l => emparejadas[l].Estado == EstadoLinea.Emparejada));
        var conArticulo = lineas.Where(l => emparejadas[l].ArticuloId is not null).ToList();
        return new ResultadoDiagnostico(
            DateTimeOffset.UtcNow, pedidos.Count, pedidos.Select(p => (DateTimeOffset?)(p.PagadoEn ?? p.CreadoEn)).Min(), pedidos.Select(p => (DateTimeOffset?)(p.PagadoEn ?? p.CreadoEn)).Max(),
            lineas.Count,
            conArticulo.Count(l => emparejadas[l].Como == ComoSeEmparejo.Codigo),
            conArticulo.Count(l => emparejadas[l].Como == ComoSeEmparejo.Variante),
            conArticulo.Count(l => emparejadas[l].Como == ComoSeEmparejo.Elegido),
            conArticulo.Count(l => noSeGuardan.Contains(emparejadas[l].ArticuloId!.Value)),
            conArticulo.Where(l => !noSeGuardan.Contains(emparejadas[l].ArticuloId!.Value)).Select(l => emparejadas[l].ArticuloId!.Value).Distinct().Count(a => !ubicados.Contains(a) && !delLocal.Contains(a)),
            Agrupar(EstadoLinea.SinEmparejar), Agrupar(EstadoLinea.Kit),
            listos, pedidos.Count - listos, pedidos.Count(p => !p.Retiro), pedidos.Count(p => p.Retiro),
            pedidos.Count(p => p.EmbaladoEnTienda), pedidos.Count(p => p.Anulado));
    }
}
