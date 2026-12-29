using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Deposito;

public static class PlantasEndpoints
{
    public record Datos(string Nombre, string Establecimiento, int Orden, double Elevacion, double? ConexionX, double? ConexionY, int NivelFisico = 0, string? FuncionOperativa = null);

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/plantas", Listar).RequerirPermiso("deposito.ver");
        grupo.MapPost("/plantas", (Datos p, AppDbContext db, CancellationToken ct) => Cambiar(null, p, db, ct)).RequerirPermiso("deposito.editar");
        grupo.MapPut("/plantas/{id:guid}", (Guid id, Datos p, AppDbContext db, CancellationToken ct) => Cambiar(id, p, db, ct)).RequerirPermiso("deposito.editar");
        grupo.MapDelete("/plantas/{id:guid}", (Guid id, AppDbContext db, CancellationToken ct) => Cambiar(id, null, db, ct)).RequerirPermiso("deposito.editar");
    }

    public static async Task<IResult> Listar(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Plantas.Where(x => !x.Archivada).OrderBy(x => x.Establecimiento)
            .ThenBy(x => x.Orden).ThenBy(x => x.Nombre).ToListAsync(ct));

    private static async Task<IResult> Cambiar(Guid? id, Datos? p, AppDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PlanoEndpoints.CerrojoPlano})", ct);
        var planta = id == null ? new Planta() : await db.Plantas.SingleOrDefaultAsync(x => x.Id == id && !x.Archivada, ct);
        if (planta == null) return Results.NotFound();
        if (p == null)
        {
            // También conservamos las ubicaciones inactivas para el historial de movimientos.
            if (id == Plano.IdUnico || await db.Ubicaciones.AnyAsync(u => u.PlantaId == id, ct)
                || await db.Estanterias.AnyAsync(e => e.PlantaId == id && e.Activa, ct))
                return Results.Conflict(new { mensaje = "Planta baja o planta con mobiliario o ubicaciones. No se puede eliminar." });
            planta.Archivada = true;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(p.Nombre) || string.IsNullOrWhiteSpace(p.Establecimiento)
                || p.FuncionOperativa?.Length > 100 || p.Nombre.Length > 80 || p.Establecimiento.Length > 80 || !double.IsFinite(p.Elevacion)
                || p.ConexionX.HasValue != p.ConexionY.HasValue || p.ConexionX < 0 || p.ConexionY < 0
                || id != null && planta.Establecimiento != p.Establecimiento.Trim())
                return Results.BadRequest(new { mensaje = "Revisá nombre, establecimiento, elevación y las dos coordenadas de conexión." });
            planta.Nombre = p.Nombre.Trim();
            planta.Establecimiento = p.Establecimiento.Trim();
            planta.Orden = p.Orden;
            planta.NivelFisico = p.NivelFisico;
            planta.FuncionOperativa = p.FuncionOperativa?.Trim();
            planta.Elevacion = p.Elevacion;
            planta.ConexionX = p.ConexionX;
            planta.ConexionY = p.ConexionY;
            if (await db.Plantas.AnyAsync(x => !x.Archivada && x.Id != planta.Id && x.Establecimiento == planta.Establecimiento
                && x.Nombre == planta.Nombre, ct))
                return Results.Conflict(new { mensaje = "Ya existe esa planta en el establecimiento." });
            if (id == null) db.Plantas.Add(planta);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(planta);
    }
}
