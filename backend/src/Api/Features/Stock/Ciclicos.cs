using System.Security.Claims;
using System.Text.Json;
using Api.Features.Deposito;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public static partial class StockEndpoints
{
    public sealed record PlanCiclico(string Criterio, string Valor, Guid OperarioId, DateOnly Fecha, int Dias);
    public sealed record PasoCiclico(string Accion, int Version, Guid? LineaId = null, decimal? Cantidad = null,
        string? Nota = null, Guid? OperarioId = null, string? Codigo = null, Guid? ArticuloId = null);

    private static void MapearCiclicos(RouteGroupBuilder g)
    {
        g.MapGet("/ciclicos", ListaCiclos).RequerirPermiso("stock.ver");
        g.MapPost("/ciclicos", Programar).RequerirPermiso("stock.configurar");
        g.MapGet("/ciclicos/{id:guid}", VerCiclo).RequerirPermiso("stock.ver");
        g.MapPost("/ciclicos/{id:guid}", PasoCiclo).RequerirPermiso("stock.ver");
    }

    private static bool Gestiona(ClaimsPrincipal yo) => yo.HasClaim(Autorizacion.ClaimPermiso,"stock.configurar");
    private static bool Cuenta(ClaimsPrincipal yo, JornadaCiclica j) =>
        yo.IdUsuario()==j.OperarioId && yo.HasClaim(Autorizacion.ClaimPermiso,"stock.mover");
    private static DateOnly HoyLocal() => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-3)).DateTime);

    private static async Task<Dictionary<Guid,string>> Contadores(AppDbContext db,CancellationToken ct)
    {
        var usuarios=await db.Usuarios.Where(u=>u.Activo).Select(u=>new {u.Id,u.NombreUsuario,u.Perfil,u.AjustesJson}).ToListAsync(ct);
        return usuarios.Where(u=>{
            var permisos=CatalogoPermisos.Efectivos(u.Perfil,CatalogoPermisos.LeerAjustes(u.AjustesJson));
            return permisos.Contains("stock.mover") && permisos.Contains("stock.ver");
        }).ToDictionary(u=>u.Id,u=>u.NombreUsuario);
    }

    private static async Task<IResult> ListaCiclos(AppDbContext db,ClaimsPrincipal yo,CancellationToken ct)
    {
        var gestion=Gestiona(yo);
        var usuario=yo.IdUsuario();
        var jornadas=await db.JornadasCiclicas.Where(j=>gestion || j.OperarioId==usuario)
            .OrderBy(j=>j.Estado=="Aprobada" || j.Estado=="Cancelada").ThenBy(j=>j.Fecha)
            .Select(j=>new {j.Id,j.Nombre,j.Fecha,j.Dias,j.Operario,j.Estado,total=j.Lineas.Count,
                hechas=j.Lineas.Count(l=>l.Completa)}).ToListAsync(ct);
        object? opciones=null;
        if(gestion)
        {
            var muebles=await db.Estanterias.Where(e=>e.Activa).Select(e=>new {e.Id,e.Pasillo,e.Numero}).ToListAsync(ct);
            opciones=new {
                operarios=await Contadores(db,ct),
                sectores=await db.Sectores.OrderBy(s=>s.Nombre).Select(s=>new {s.Id,s.Nombre}).ToListAsync(ct),
                muebles=muebles.Select(e=>new {e.Id,nombre=CodigosUbicacion.DeEstanteria(e.Pasillo,e.Numero)}).OrderBy(e=>e.nombre),
                marcas=await db.Articulos.Where(a=>a.Activo && !a.NoSeGuarda && a.MarcaLocal!=null).Select(a=>a.MarcaLocal).Distinct().Order().ToListAsync(ct),
                categorias=await db.Articulos.Where(a=>a.Activo && !a.NoSeGuarda && a.CategoriaLocal!=null).Select(a=>a.CategoriaLocal).Distinct().Order().ToListAsync(ct)
            };
        }
        return Results.Ok(new {jornadas,opciones,hoy=HoyLocal()});
    }

    private static void RegistrarCiclo(AppDbContext db,JornadaCiclica j,ClaimsPrincipal yo,string accion,object detalle)
    {
        j.Version++;
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            Entidad="JornadaCiclica",EntidadId=j.Id.ToString(),Accion=accion,Descripcion=j.Nombre,
            FechaHora=DateTimeOffset.UtcNow,UsuarioId=yo.IdUsuario(),Usuario=yo.FindFirstValue("usuario")??"",
            DetalleJson=JsonSerializer.Serialize(detalle,Json)
        });
    }

    private static async Task<IResult> VerCiclo(Guid id,AppDbContext db,ClaimsPrincipal yo,CancellationToken ct)
    {
        var j=await db.JornadasCiclicas.AsNoTracking().Include(x=>x.Lineas).SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(j==null) return Results.NotFound();
        if(!Gestiona(yo) && !Cuenta(yo,j)) return Results.Forbid();
        var revisar=Gestiona(yo) && j.Estado is "En revisión" or "Aprobada";
        var ids=j.Lineas.Where(l=>l.ArticuloId.HasValue).Select(l=>l.ArticuloId!.Value).Distinct().ToList();
        var abc=await RotacionAbc.Clases(db,ids,ct);
        var codigos=await db.Articulos.Where(a=>ids.Contains(a.Id)).Select(a=>new {a.Id,a.Codigo,a.CodigosBarra}).ToListAsync(ct);
        var historial=await db.RegistrosAuditoria.Where(r=>r.Entidad=="JornadaCiclica" && r.EntidadId==id.ToString())
            .OrderByDescending(r=>r.Id).Select(r=>new {r.Accion,r.Usuario,r.FechaHora,r.DetalleJson}).ToListAsync(ct);
        return Results.Ok(new {j.Id,j.Nombre,j.Fecha,j.Dias,j.Operario,j.Estado,j.Version,codigos,mia=Cuenta(yo,j),
            lineas=j.Lineas.OrderBy(l=>abc.GetValueOrDefault(l.ArticuloId??Guid.Empty)??"Z").ThenBy(l=>l.Lugar).ThenBy(l=>l.Producto).Select(l=>new {
                prioridad=abc.GetValueOrDefault(l.ArticuloId??Guid.Empty),
                l.Id,l.Lugar,l.Producto,l.ArticuloId,l.Cantidad,l.Completa,l.Recontar,l.Usuario,l.ContadaEn,
                saldo=revisar?(decimal?)l.Saldo:null
            }),
            historial=historial.Select(h=>new {h.Accion,h.Usuario,h.FechaHora,detalle=revisar?h.DetalleJson:null})
        });
    }

    private static IQueryable<Ubicacion> LugaresCiclicos(AppDbContext db) =>
        db.Ubicaciones.Where(u=>u.Activa && !db.Contenedores.Any(c=>c.NichoId==u.Id)
            && (!u.EsContenedor || db.Contenedores.Any(c=>c.Id==u.Id && c.NichoId!=null))
            && (u.ZonaId==null || db.Zonas.Any(z=>z.Id==u.ZonaId && z.Activa && z.Tipo!=TipoZona.Recepcion && z.Tipo!=TipoZona.Cuarentena)));

    private static async Task<IResult> Programar(PlanCiclico p,AppDbContext db,ClaimsPrincipal yo,CancellationToken ct)
    {
        var valor=p.Valor?.Trim();
        if(string.IsNullOrEmpty(valor) || valor.Length>100 || p.Fecha==default || p.Fecha.Year>9900 || p.Dias is <0 or >3650)
            return Invalido("plan","Revisá el alcance, la fecha y el intervalo en días.");
        var operario=(await Contadores(db,ct)).GetValueOrDefault(p.OperarioId);
        if(operario==null) return Invalido("operario","Elegí un operario habilitado.");
        Guid.TryParse(valor,out var clave);
        string? nombre=null;
        switch(p.Criterio)
        {
            case "Sector": nombre=await db.Sectores.Where(s=>s.Id==clave).Select(s=>s.Nombre).SingleOrDefaultAsync(ct); break;
            case "Mobiliario":
                var e=await db.Estanterias.SingleOrDefaultAsync(e=>e.Activa && e.Id==clave,ct);
                if(e!=null) nombre=CodigosUbicacion.DeEstanteria(e.Pasillo,e.Numero);
                break;
            case "Ubicación":
                var u=await LugaresCiclicos(db).SingleOrDefaultAsync(u=>u.Codigo==valor,ct);
                if(u!=null) { nombre=u.Codigo; valor=u.Id.ToString(); }
                break;
            case "Marca": case "Categoría": case "SKU":
                if(await ArticulosCiclo(db,p.Criterio,valor).AnyAsync(ct)) nombre=valor;
                break;
        }
        if(nombre==null) return Invalido("alcance","No existe un alcance habilitado con ese valor.");
        var j=new JornadaCiclica {Criterio=p.Criterio,Valor=valor,Nombre=p.Criterio+" · "+nombre,
            Fecha=p.Fecha,Dias=p.Dias,OperarioId=p.OperarioId,Operario=operario};
        db.JornadasCiclicas.Add(j);
        RegistrarCiclo(db,j,yo,"Programada",p);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new {j.Id});
    }

    private static IQueryable<Articulo> ArticulosCiclo(AppDbContext db,string criterio,string valor)
    {
        var q=db.Articulos.Where(a=>a.Activo && !a.NoSeGuarda);
        return criterio switch {
            "Marca"=>q.Where(a=>a.MarcaLocal==valor),
            "Categoría"=>q.Where(a=>a.CategoriaLocal==valor),
            "SKU"=>q.Where(a=>a.Codigo==valor),
            _=>q
        };
    }
}
