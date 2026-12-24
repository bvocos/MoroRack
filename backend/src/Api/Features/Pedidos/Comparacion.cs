using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>
/// Lo que dice Dux contra lo que hay en las ubicaciones. Dux descuenta al pagar: antes de comparar se le suma lo pagado que
/// todavía no salió del estante (de un pedido a medio retirar, sólo lo que falta). Lo que «salió sin registrar» ya no está en
/// el estante, así que no se suma. Lo que no se guarda en el depósito no se compara.
/// - Sin ubicar: según Dux tendría que haber más de lo que está ubicado.
/// - Sobrante: hay ubicado más de lo que dice Dux.
/// - Local: lo marcado «Local» no queda sin ubicar: la diferencia está en el local (según Dux, no es un conteo).
/// </summary>
public static class Comparacion
{
    public const int Maximo = 500;

    public sealed record Fila(Guid Id, string Codigo, string Nombre, string? Talle, string? Color, decimal? Dux, decimal Pendiente, decimal Ubicado, bool EnLocal = false)
    {
        /// <summary>Lo que tendría que estar en las ubicaciones. Null si Dux no informa stock.</summary>
        public decimal? Esperado => Dux is { } d ? d + Pendiente : null;
        public decimal? Diferencia => Esperado is { } e ? e - Ubicado : null;
        /// <summary>Lo que está en el local, si está marcado Local y Dux informa stock.</summary>
        public decimal? Local => EnLocal && Diferencia is { } d ? Math.Max(0, d) : null;
        public bool SinUbicar => !EnLocal && Diferencia > 0;
    }

    /// <summary>Lo pagado que falta sacar del estante, por artículo.</summary>
    public static async Task<Dictionary<Guid, decimal>> Pendiente(AppDbContext db, CancellationToken ct)
    {
        var pedidos = await db.Pedidos.AsNoTracking().Include(p => p.Lineas)
            .Where(p => !p.Cancelado && !p.SalioSinRegistrar && p.Estado != EstadoPedido.Despachado).ToListAsync(ct);
        var lineas = pedidos.SelectMany(p => p.Lineas).Where(l => l.ArticuloId is not null).ToList();
        var retirado = await Preparacion.Retirado(db, lineas.Select(l => l.Id).ToList(), ct);
        var articulos = await Preparacion.Articulos(db, lineas, ct);
        return pedidos.SelectMany(p => p.Lineas.Where(l => l.ArticuloId is not null)
                .Select(l => (Articulo: l.ArticuloId!.Value, Falta: new AvanceLinea(Preparacion.Requerido(p, l, articulos), retirado.GetValueOrDefault(l.Id)).Falta)))
            .GroupBy(x => x.Articulo).ToDictionary(g => g.Key, g => g.Sum(x => x.Falta));
    }

    public static async Task<List<Fila>> Calcular(AppDbContext db, CancellationToken ct)
    {
        var pendiente = await Pendiente(db, ct);
        var ubicado = await db.Movimientos.AsNoTracking().GroupBy(m => m.ArticuloId)
            .Select(g => new { g.Key, Cantidad = g.Sum(m => m.HaciaId != null ? m.Cantidad : 0) - g.Sum(m => m.DesdeId != null ? m.Cantidad : 0) })
            .ToDictionaryAsync(x => x.Key, x => x.Cantidad, ct);
        // Los que tienen algo que comparar: stock en Dux distinto de cero, algo ubicado o algo pendiente.
        var articulos = await db.Articulos.AsNoTracking().Where(a => !a.NoSeGuarda && (a.Activo || a.Stock != 0))
            .Select(a => new { a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.Stock, a.EnLocal }).ToListAsync(ct);
        return articulos
            .Select(a => new Fila(a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.Stock, pendiente.GetValueOrDefault(a.Id), ubicado.GetValueOrDefault(a.Id), a.EnLocal))
            .Where(f => f.Diferencia is null ? f.Ubicado != 0 || f.Pendiente != 0 : f.Diferencia != 0)
            .ToList();
    }

    /// <summary>
    /// Las diferencias, de la más grande a la más chica. <paramref name="tipo"/>: «sinUbicar», «sobrante» o «sinDato» (Dux
    /// no informa stock). <paramref name="buscar"/> filtra por código, nombre, talle o color.
    /// </summary>
    public static async Task<IResult> Ver(string? tipo, string? buscar, AppDbContext db, CancellationToken ct)
    {
        var filas = await Calcular(db, ct);
        var resumen = new
        {
            sinUbicar = filas.Count(f => f.SinUbicar), unidadesSinUbicar = filas.Where(f => f.SinUbicar).Sum(f => f.Diferencia ?? 0),
            enLocal = filas.Count(f => f.Local > 0), unidadesEnLocal = filas.Sum(f => f.Local ?? 0),
            sobrante = filas.Count(f => f.Diferencia < 0), unidadesSobrantes = -filas.Where(f => f.Diferencia < 0).Sum(f => f.Diferencia ?? 0),
            sinDato = filas.Count(f => f.Diferencia is null), duxNegativo = filas.Count(f => f.Dux < 0),
        };
        IEnumerable<Fila> lista = tipo switch
        {
            "sobrante" => filas.Where(f => f.Diferencia < 0),
            "sinDato" => filas.Where(f => f.Diferencia is null),
            "local" => filas.Where(f => f.Local > 0),
            _ => filas.Where(f => f.SinUbicar),
        };
        if (buscar?.Trim() is { Length: > 0 } texto)
            foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                lista = lista.Where(f => SincronizadorDux.Normalizar($"{f.Codigo} {f.Nombre} {f.Talle} {f.Color}").Contains(palabra));
        var ordenada = lista.OrderByDescending(f => Math.Abs(f.Diferencia ?? f.Ubicado)).ThenBy(f => f.Codigo, StringComparer.Ordinal).ToList();
        return Results.Ok(new
        {
            resumen, total = ordenada.Count,
            filas = ordenada.Take(Maximo).Select(f => new { f.Id, f.Codigo, f.Nombre, f.Talle, f.Color, f.Dux, f.Pendiente, f.Ubicado, f.Esperado, f.Diferencia, f.EnLocal, f.Local }),
        });
    }
}
