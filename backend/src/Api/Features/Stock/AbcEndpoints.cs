using System.Data;
using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

internal static class AbcEndpoints
{
    internal sealed record Cambio(string Id,string? Clase,string Motivo,int Version);

    internal static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/abc",Leer).RequerirPermiso("stock.ver");
        grupo.MapPost("/abc/calcular",Manual).RequerirPermiso("stock.configurar");
        grupo.MapPut("/abc/excepcion",Excepcion).RequerirPermiso("stock.configurar");
    }

    private static async Task<IResult> Leer(AppDbContext db,CancellationToken ct,string? nivel,string? clase,string? buscar,int? pagina)
    {
        var plan=await db.PlanesAbc.AsNoTracking().SingleOrDefaultAsync(ct)??new PlanAbc();
        var todos=db.ResultadosAbc.AsNoTracking().Where(x=>x.Vigente);
        var q=nivel=="SKU"?todos.Where(r=>r.ArticuloId==null):todos.Where(r=>r.ArticuloId!=null);
        if(!string.IsNullOrWhiteSpace(buscar))
        {
            var texto=buscar.Trim().ToLowerInvariant();
            q=q.Where(r=>r.Sku.ToLower().Contains(texto) || r.Nombre.ToLower().Contains(texto));
        }
        var filas=from r in q
                  join s in todos on "S:"+r.Sku equals s.Id
                  select new {r.Id,r.Sku,r.Nombre,r.ArticuloId,r.Salidas,r.Unidades,r.Clase,r.Excepcion,
                      motivo=r.Excepcion!=null?r.Motivo:s.Motivo,efectiva=r.Excepcion??s.Excepcion??r.Clase};
        if(clase=="Sin historial") filas=filas.Where(r=>r.Clase==null);
        else if(clase=="Manual") filas=filas.Where(r=>r.motivo!=null);
        else if(!string.IsNullOrEmpty(clase)) filas=filas.Where(r=>r.efectiva==clase);
        var total=await filas.CountAsync(ct);
        var lista=await filas.OrderBy(x=>x.efectiva??"Z")
            .ThenByDescending(x=>plan.Metrica=="Unidades"?x.Unidades:x.Salidas)
            .ThenBy(x=>x.Sku).ThenBy(x=>x.Id).Skip(Math.Clamp(pagina??0,0,100000)*40).Take(40).ToListAsync(ct);
        return Results.Ok(new {plan,total,lista});
    }

    private static void Auditar(AppDbContext db,ClaimsPrincipal? yo,string accion,string id,object datos) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            Entidad="ClasificacionABC",EntidadId=id,Accion=accion,Descripcion="Clasificación ABC",
            FechaHora=DateTimeOffset.UtcNow,UsuarioId=yo?.IdUsuario(),Usuario=yo?.FindFirstValue("usuario")??"Sistema",
            DetalleJson=JsonSerializer.Serialize(datos)
        });

    // Serializa cálculos y excepciones sin bloquear los movimientos de stock.
    private static async Task Bloquear(AppDbContext db,CancellationToken ct) =>
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(761203, 15)",ct);

    private static async Task<IResult> Manual(PlanAbc p,AppDbContext db,ClaimsPrincipal yo,CancellationToken ct)
    {
        if(!RotacionAbc.Valido(p)) return Results.BadRequest(new {title="Revisá período, métrica, mínimo, frecuencia y umbrales (0 < A < B < 100)."});
        return await Recalcular(db,p,yo,ct);
    }

    internal static async Task<IResult> Recalcular(AppDbContext db,PlanAbc? p,ClaimsPrincipal? yo,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead,ct);
        await Bloquear(db,ct);
        var plan=await db.PlanesAbc.SingleOrDefaultAsync(ct);
        var ahora=DateTimeOffset.UtcNow;
        if(p==null && (plan==null || !RotacionAbc.Vencido(plan,ahora))) return Results.NoContent();
        if(plan==null) {plan=new PlanAbc();db.PlanesAbc.Add(plan);}
        if(p!=null)
        {
            if(plan.Version!=p.Version) return Results.Conflict(new {title="Actualizá la clasificación antes de recalcular."});
            (plan.Dias,plan.Metrica,plan.Minimo,plan.HastaA,plan.HastaB,plan.CadaDias)=
                (p.Dias,p.Metrica,p.Minimo,p.HastaA,p.HastaB,p.CadaDias);
        }
        await RotacionAbc.Calcular(db,plan,ahora,ct);
        Auditar(db,yo,p==null?"Cálculo periódico":"Cálculo manual","1",plan);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    private static async Task<IResult> Excepcion(Cambio p,ClaimsPrincipal yo,AppDbContext db,CancellationToken ct)
    {
        if(p.Clase is not ("A" or "B" or "C" or null) || string.IsNullOrWhiteSpace(p.Motivo) || p.Motivo.Length>200)
            return Results.BadRequest(new {title="Elegí una clase e indicá un motivo de hasta 200 caracteres."});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await Bloquear(db,ct);
        var plan=await db.PlanesAbc.SingleOrDefaultAsync(ct);
        if(plan==null || p.Version!=plan.Version) return Results.Conflict(new {title="La clasificación cambió. Actualizá antes de editar."});
        var fila=await db.ResultadosAbc.SingleOrDefaultAsync(r=>r.Vigente && r.Id==p.Id,ct);
        if(fila==null) return Results.NotFound();
        Auditar(db,yo,"Excepción ABC",fila.Id,new {anterior=fila.Excepcion,p.Clase,p.Motivo,fila.Sku});
        fila.Excepcion=p.Clase;
        fila.Motivo=p.Clase==null?null:p.Motivo.Trim();
        plan.Version++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }
}

internal sealed class ProgramadorAbc(IServiceScopeFactory scopes,ILogger<ProgramadorAbc> log):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var reloj=new PeriodicTimer(TimeSpan.FromMinutes(5));
        while(await reloj.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var plan=await db.PlanesAbc.AsNoTracking().SingleOrDefaultAsync(ct);
                if(plan!=null && RotacionAbc.Vencido(plan,DateTimeOffset.UtcNow))
                    await AbcEndpoints.Recalcular(db,null,null,ct);
            }
            catch(Exception ex) when(!ct.IsCancellationRequested) {log.LogError(ex,"No se pudo recalcular ABC");}
        }
    }
}
