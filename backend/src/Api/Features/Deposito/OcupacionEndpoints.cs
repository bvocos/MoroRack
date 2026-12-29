using System.Data;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Deposito;

internal static class OcupacionEndpoints
{
    internal sealed record Medidas(double? Ancho, double? Alto, double? Fondo, double? PesoKg,
        string Origen, bool Giro, int? Capas);

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/ocupacion", Leer).RequerirPermiso("deposito.ver").RequerirPermiso("stock.ver");
        grupo.MapPut("/medidas/{id:guid}", Guardar).RequerirPermiso("stock.configurar");
    }

    private static async Task<IResult> Leer(Guid? plantaId, Guid? articuloId, AppDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var version = await db.Planos.Where(x => x.Id == (plantaId ?? Plano.IdUnico)).Select(p => p.Version).SingleOrDefaultAsync(ct);
        var saldos = await Saldos.Calcular(db, ct: ct);
        var fijas = await db.Articulos.Where(a => a.UbicacionFijaId != null && !a.NoSeGuarda && a.Activo)
            .Select(a => a.UbicacionFijaId!.Value).Distinct().ToListAsync(ct);
        var ids = saldos.Select(s => s.UbicacionId).Union(fijas).ToList();
        var ubicaciones = await db.Ubicaciones.Where(u => u.PlantaId == (plantaId ?? Plano.IdUnico) && ids.Contains(u.Id))
            .Select(u => new { u.Id, u.EstanteriaId, u.Nivel, u.Posicion, u.CaraB, u.EsContenedor, u.ZonaId }).ToListAsync(ct);
        var delPiso = ubicaciones.Select(u => u.Id).ToHashSet();
        saldos.RemoveAll(s => !delPiso.Contains(s.UbicacionId));
        fijas.RemoveAll(id => !delPiso.Contains(id));
        var productos = saldos.Select(s => s.ArticuloId).Distinct().ToList();
        if (articuloId.HasValue) productos.Add(articuloId.Value);
        var medidas = await db.MedidasArticulos.Where(m => productos.Contains(m.Id))
            .Select(m => new { m.Id, m.Ancho, m.Alto, m.Fondo, m.PesoKg, m.Origen, m.Giro, m.Capas }).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { version, saldos, fijas, ubicaciones, medidas });
    }

    private static async Task<IResult> Guardar(Guid id, Medidas p, AppDbContext db, CancellationToken ct)
    {
        double?[] valores = [p.Ancho, p.Alto, p.Fondo, p.PesoKg];
        if (valores.Any(v => v.HasValue && (!double.IsFinite(v.Value) || v <= 0)) ||
            p.Capas is <= 0 || p.Origen is not ("Medida" or "Estimada" or "Desconocida") ||
            (p.Origen == "Desconocida" && valores.Take(3).Any(v => v.HasValue)))
            return Results.BadRequest(new { mensaje = "Revisá el origen, las medidas positivas y el límite de capas." });
        if (!await db.Articulos.AnyAsync(a => a.Id == id, ct)) return Results.NotFound();
        var m = await db.MedidasArticulos.SingleOrDefaultAsync(m => m.Id == id, ct);
        if (m == null)
        {
            m = new MedidaArticulo { Id = id };
            db.MedidasArticulos.Add(m);
        }
        (m.Ancho, m.Alto, m.Fondo, m.PesoKg, m.Giro, m.Capas) = (p.Ancho, p.Alto, p.Fondo, p.PesoKg, p.Giro, p.Capas);
        m.Origen = valores.Take(3).All(v => v == null) ? "Desconocida" : p.Origen;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
