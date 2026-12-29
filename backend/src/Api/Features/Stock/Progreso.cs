using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public static partial class StockEndpoints
{
    public sealed record Conteo(Guid ArticuloId, Guid UbicacionId, [property: JsonRequired] decimal Cantidad,
        [property: JsonRequired] long RevisionStock, Guid IdLectura, Guid? SectorId = null);
    public sealed record Clasificacion(string? Marca, string? Categoria);
    internal sealed record Verificacion(decimal Cantidad, string Usuario, DateTimeOffset FechaHora);
    private const string AccionConteo = "Conteo físico";

    private static async Task<long> Revision(AppDbContext db, Guid id, CancellationToken ct) =>
        await db.Movimientos.Where(m=>m.ArticuloId==id).MaxAsync(m=>(long?)m.Id,ct) ?? 0;

    private static IResult StockCambio() => Conflicto("stockCambio","El stock cambió. Volvé a leer el producto y revisá la cantidad.");

    private static IQueryable<RegistroAuditoria> Conteos(AppDbContext db, Guid id) =>
        db.RegistrosAuditoria.AsNoTracking().Where(r=>r.Entidad=="Articulo" && r.EntidadId==id.ToString() && r.Accion==AccionConteo);

    // Un conteo es evidencia, nunca una entrada de stock. Cada movimiento invalida solo sus extremos.
    private static async Task<Dictionary<Guid,Verificacion>> Vigentes(AppDbContext db, Guid id, CancellationToken ct)
        => (await Verificaciones(db,id,ct)).GetValueOrDefault(id) ?? [];

    internal static async Task<Dictionary<Guid,Dictionary<Guid,Verificacion>>> Verificaciones(AppDbContext db, Guid? articulo, CancellationToken ct,
        Dictionary<Guid,DateTimeOffset>? ultimas = null)
    {
        var consulta = articulo is Guid id ? Conteos(db,id) : db.RegistrosAuditoria.AsNoTracking()
            .Where(r=>r.Entidad=="Articulo" && r.Accion==AccionConteo);
        var registros = await consulta.OrderByDescending(r=>r.Id)
            .Select(r=>new {r.DetalleJson,r.Usuario,r.FechaHora}).ToListAsync(ct);
        var resultado = new Dictionary<Guid,Dictionary<Guid,Verificacion>>();
        if (registros.Count==0) return resultado;
        var movimientos = db.Movimientos.AsNoTracking();
        if (articulo.HasValue) movimientos = movimientos.Where(m=>m.ArticuloId==articulo.Value);
        var ultimos = await movimientos.Where(m=>m.DesdeId!=null).Select(m=>new {m.ArticuloId,Lugar=m.DesdeId!.Value,m.Id})
            .Concat(movimientos.Where(m=>m.HaciaId!=null).Select(m=>new {m.ArticuloId,Lugar=m.HaciaId!.Value,m.Id}))
            .GroupBy(m=>new {m.ArticuloId,m.Lugar}).Select(g=>new {g.Key.ArticuloId,g.Key.Lugar,Ultimo=g.Max(m=>m.Id)})
            .ToDictionaryAsync(m=>(m.ArticuloId,m.Lugar),m=>m.Ultimo,ct);
        foreach (var r in registros)
        {
            var c = JsonSerializer.Deserialize<Conteo>(r.DetalleJson)!;
            ultimas?.TryAdd(c.ArticuloId,r.FechaHora);
            if (ultimos.GetValueOrDefault((c.ArticuloId,c.UbicacionId))>c.RevisionStock) continue;
            if (!resultado.TryGetValue(c.ArticuloId,out var lugares)) resultado[c.ArticuloId]=lugares=[];
            lugares.TryAdd(c.UbicacionId,new(c.Cantidad,r.Usuario,r.FechaHora));
        }
        return resultado;
    }

    private static async Task<bool> EnSector(AppDbContext db, Guid ubicacion, Guid sector, CancellationToken ct)
    {
        var ficha=(await Fichas(db,[ubicacion],ct)).GetValueOrDefault(ubicacion);
        return ficha?.EstanteriaId is Guid id && await db.Estanterias.AnyAsync(e=>e.Id==id && e.SectorId==sector,ct);
    }

    private static async Task<IResult> Contar(Conteo p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (p.Cantidad!=0 && ErrorCantidad(p.Cantidad) is string error) return Invalido("cantidad",error);
        if (p.IdLectura==Guid.Empty) return Invalido("idLectura","Falta la identificación del conteo.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db,ct);
        var anteriores=await Conteos(db,p.ArticuloId).OrderByDescending(r=>r.Id).Select(r=>r.DetalleJson).ToListAsync(ct);
        foreach (var registro in anteriores)
        {
            var anterior=JsonSerializer.Deserialize<Conteo>(registro)!;
            if (anterior.IdLectura==p.IdLectura)
                return anterior==p ? Results.Ok() : Conflicto("lecturaRepetida","Ese conteo ya se registró con otros datos.");
        }
        if (p.RevisionStock!=await Revision(db,p.ArticuloId,ct)) return StockCambio();
        var articulo=await db.Articulos.SingleOrDefaultAsync(a=>a.Id==p.ArticuloId,ct);
        var lugar=(await Fichas(db,[p.UbicacionId],ct)).GetValueOrDefault(p.UbicacionId);
        if (articulo is null || lugar is not {Activa:true}) return Results.NotFound();
        if (articulo.NoSeGuarda || await db.Contenedores.AnyAsync(c=>c.NichoId==p.UbicacionId,ct))
            return Conflicto("destino","Revisá el artículo o escaneá el contenedor.");
        if (p.SectorId is Guid sector && !await EnSector(db,p.UbicacionId,sector,ct))
            return Conflicto("sector","La ubicación no pertenece al sector elegido.");
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            Accion=AccionConteo,Entidad="Articulo",EntidadId=p.ArticuloId.ToString(),UsuarioId=persona.IdUsuario(),
            Usuario=persona.FindFirstValue("usuario")??"",FechaHora=DateTimeOffset.UtcNow,
            Descripcion=$"{articulo.Visible()} · {lugar.Codigo} · {p.Cantidad}",DetalleJson=JsonSerializer.Serialize(p,Json)
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    private static async Task<IResult> Clasificar(Guid id, Clasificacion p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (p.Marca?.Length>100 || p.Categoria?.Length>100) return Invalido("clasificacion","Máximo 100 caracteres por campo.");
        var a=await db.Articulos.SingleOrDefaultAsync(a=>a.Id==id,ct);
        if (a is null) return Results.NotFound();
        var antes=new Clasificacion(a.MarcaLocal,a.CategoriaLocal);
        var ahora=new Clasificacion(p.Marca?.Trim() is {Length:>0} m ? m : null,p.Categoria?.Trim() is {Length:>0} c ? c : null);
        if (antes==ahora) return Results.Ok();
        (a.MarcaLocal,a.CategoriaLocal)=(ahora.Marca,ahora.Categoria);
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            Accion="Clasificación local",Entidad="Articulo",EntidadId=id.ToString(),UsuarioId=persona.IdUsuario(),
            Usuario=persona.FindFirstValue("usuario")??"",FechaHora=DateTimeOffset.UtcNow,
            Descripcion=a.Visible(),DetalleJson=JsonSerializer.Serialize(new {antes,ahora},Json)
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok();
    }

    private static async Task<IResult> Progreso(string? producto,string? marca,string? categoria,int? pagina,AppDbContext db,CancellationToken ct)
    {
        var q=db.Articulos.AsNoTracking().Where(a=>a.Activo && !a.NoSeGuarda);
        if (!string.IsNullOrWhiteSpace(marca)) q=q.Where(a=>a.MarcaLocal==marca);
        if (!string.IsNullOrWhiteSpace(categoria)) q=q.Where(a=>a.CategoriaLocal==categoria);
        if (!string.IsNullOrWhiteSpace(producto))
        {
            var texto=producto.Trim().ToLowerInvariant();
            q=q.Where(a=>a.Codigo.ToLower().Contains(texto) || a.Nombre.ToLower().Contains(texto) || a.CodigosBarra.Contains(producto));
        }
        var filas=await q.OrderBy(a=>a.Codigo).ThenBy(a=>a.Id).Skip(Math.Clamp(pagina??0,0,1000000)*25).Take(26).ToListAsync(ct);
        var ids=filas.Select(a=>a.Id).ToArray();
        var saldos=await Saldos.Calcular(db,ct:ct,articulos:ids);
        var totales=saldos.ToLookup(s=>s.ArticuloId);
        return Results.Ok(new {
            sectores=await db.Sectores.OrderBy(s=>s.Nombre).Select(s=>new {s.Id,s.Nombre}).ToListAsync(ct),
            marcas=await db.Articulos.Where(a=>a.MarcaLocal!=null).Select(a=>a.MarcaLocal).Distinct().OrderBy(m=>m).ToListAsync(ct),
            categorias=await db.Articulos.Where(a=>a.CategoriaLocal!=null).Select(a=>a.CategoriaLocal).Distinct().OrderBy(c=>c).ToListAsync(ct),
            mas=filas.Count>25,
            filas=filas.Take(25).Select(a=>new { articulo=Datos(a), ubicado=totales[a.Id].Sum(s=>s.Cantidad) })
        });
    }
}
