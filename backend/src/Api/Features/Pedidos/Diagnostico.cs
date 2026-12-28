using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>Un artículo de Dux que podría ser el producto: con talle, color y stock para que elija una persona.</summary>
public sealed record CandidatoDiagnostico(Guid Id, string Codigo, string Nombre, string? Talle, string? Color, decimal? Stock, bool Activo);

/// <summary>Un producto de Tienda Nube por Id de variante: lo elegido se recuerda por ese Id.</summary>
public sealed record ProductoPorRevisar(long? IdVariante, long? IdProducto, string? Sku, string? Variante, string Nombre, string Motivo, int Pedidos, decimal Unidades,
    List<CandidatoDiagnostico> Candidatos, Guid? Sugerido);

/// <summary>Una forma de entrega: cómo se clasificó y con qué datos, para revisarlo con los pedidos reales.</summary>
public sealed record EntregaDiagnostico(string? Nombre, bool Retiro, string Criterio, int Pedidos);

public sealed record ResultadoDiagnostico(
    DateTimeOffset FechaHora, int Pedidos, DateTimeOffset? Desde, DateTimeOffset? Hasta, int Lineas,
    int PorCodigo, int PorVariante, int Elegidas, int NoSeGuardan, int SinUbicar,
    List<ProductoPorRevisar> SinEmparejar, List<ProductoPorRevisar> Kits,
    int Listos, int ConProblemas, int Envio, int Retiro, int YaEmbalados, int Anulados, int Parciales, List<EntregaDiagnostico> Entregas);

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

        // Los candidatos: los artículos de Dux con ese código (sin distinguir mayúsculas), activos primero.
        var codigos = lineas.Where(l => l.Sku is not null && emparejadas[l].Estado == EstadoLinea.SinEmparejar).Select(l => l.Sku!.ToLowerInvariant()).Distinct().ToList();
        var conCodigo = (await db.Articulos.AsNoTracking().Where(a => codigos.Contains(a.Codigo.ToLower())).ToListAsync(ct))
            .ToLookup(a => a.Codigo.ToLowerInvariant());

        List<ProductoPorRevisar> Agrupar(EstadoLinea estado) => pedidos
            .SelectMany(p => p.Lineas.Where(l => emparejadas[l].Estado == estado).Select(l => (p.Id, l)))
            // Por Id de variante: dos productos de Tienda Nube con el mismo SKU (A206 Blue y White) son dos filas.
            .GroupBy(x => (x.l.IdVariante, Sku: x.l.IdVariante is null ? x.l.Sku : null, Variante: x.l.IdVariante is null && x.l.Valores.Count > 0 ? string.Join(" / ", x.l.Valores) : null))
            .Select(g =>
            {
                var l = g.First().l;
                var candidatos = estado == EstadoLinea.SinEmparejar && l.Sku is not null ? conCodigo[l.Sku.ToLowerInvariant()].ToList() : [];
                return new ProductoPorRevisar(l.IdVariante, l.IdProducto, l.Sku, l.Valores.Count > 0 ? string.Join(" / ", l.Valores) : null, l.Nombre,
                    emparejadas[l].Motivo ?? "", g.Select(x => x.Id).Distinct().Count(), g.Sum(x => x.l.Cantidad),
                    candidatos.OrderByDescending(a => a.Activo).ThenBy(a => a.Talle).ThenBy(a => a.Color)
                        .Select(a => new CandidatoDiagnostico(a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.Stock, a.Activo)).ToList(),
                    Emparejador.Sugerir(l, candidatos));
            })
            .OrderByDescending(x => x.Pedidos).ThenBy(x => x.Sku).ThenBy(x => x.Nombre).ToList();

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
            pedidos.Count(p => p.EmbaladoEnTienda), pedidos.Count(p => p.Anulado),
            pedidos.Count(p => p.Envio is "partially_packed" or "partially_fulfilled"),
            pedidos.GroupBy(p => (p.Entrega.Nombre, p.Entrega.Retiro, p.Entrega.Criterio))
                .Select(g => new EntregaDiagnostico(g.Key.Nombre, g.Key.Retiro, g.Key.Criterio, g.Count())).OrderByDescending(e => e.Pedidos).ToList());
    }
}
