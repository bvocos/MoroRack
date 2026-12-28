using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public static partial class PedidosEndpoints
{
    public sealed record Lote(Guid[]? Pedidos, Guid? OperarioId);
    private const string Asignacion = "Asignación de picking";

    private static async Task<Dictionary<Guid,string>> Operarios(AppDbContext db, CancellationToken ct)
    {
        var usuarios = await db.Usuarios.AsNoTracking().Where(u=>u.Activo)
            .Select(u=>new {u.Id,u.NombreUsuario,u.Perfil,u.AjustesJson}).ToListAsync(ct);
        return usuarios.Where(u=>CatalogoPermisos.Efectivos(u.Perfil,CatalogoPermisos.LeerAjustes(u.AjustesJson))
            .Contains("pedidos.armar")).ToDictionary(u=>u.Id,u=>u.NombreUsuario);
    }

    private static void AuditarPicking(AppDbContext db, ClaimsPrincipal yo, Pedido p, string accion, object detalle) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            UsuarioId=yo.IdUsuario(), Usuario=Nombre(yo), FechaHora=DateTimeOffset.UtcNow,
            Entidad="Pedido", EntidadId=p.Id.ToString(), Descripcion=$"Pedido {p.Numero}",
            Accion=accion, DetalleJson=JsonSerializer.Serialize(detalle,Json)
        });

    private static async Task<IResult> Asignar(Lote lote, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var ids=lote.Pedidos?.Distinct().Order().ToArray();
        if (ids is not {Length: >0 and <=50}) return Invalido("pedidos","Elegí entre 1 y 50 pedidos.");
        if(yo.IdUsuario() is not Guid propio) return Results.Forbid();
        var usuario=lote.OperarioId ?? propio;
        var nombre=Nombre(yo);
        if (usuario!=propio)
        {
            if (!yo.HasClaim(Autorizacion.ClaimPermiso,"pedidos.emparejar")) return Results.Forbid();
            if (!(await Operarios(db,ct)).TryGetValue(usuario,out nombre))
                return Invalido("operario","Elegí un operario activo con permiso para armar.");
        }
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db,ct);
        var ahora=DateTimeOffset.UtcNow;
        var libre=ahora-TomadoSinActividad;
        foreach(var id in ids)
        {
            var p=await db.Pedidos.SingleOrDefaultAsync(p=>p.Id==id,ct);
            if(p is null) return Results.NotFound();
            if(p.Cancelado) return Conflicto("cancelado","El pedido se canceló en Tienda Nube.");
            if(p.SalioSinRegistrar || p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando))
                return Conflicto("estado",$"El pedido {p.Numero} no está disponible para armar.");
            if(p.ArmandoPorId!=null && p.ArmandoPorId!=usuario && p.ArmandoDesde>libre)
                return Conflicto("tomado",$"Lo está armando {p.ArmandoPor}.",new {p.ArmandoPor});
            if(p.ArmandoPorId!=usuario || p.ArmandoDesde<=libre)
                AuditarPicking(db,yo,p,Asignacion,new {usuario,nombre,pedidos=ids});
            p.ArmandoPorId=usuario;
            p.ArmandoPor=nombre;
            p.ArmandoDesde=ahora;
            p.Estado=EstadoPedido.Armando;
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new {pedidos=ids,operario=nombre});
    }

    public sealed record Incidencia(Guid LineaId, string? Nota);
    private static async Task<IResult> Faltante(Guid id, Incidencia incidencia, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if(incidencia.Nota?.Trim() is not {Length:>0 and <=300} nota) return Invalido("nota","Describí el faltante.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db,ct);
        if(await Buscar(db,id,ct) is not { } p) return Results.NotFound();
        var avance=await Preparacion.Avance(db,p,ct);
        if(p.Cancelado || p.Estado!=EstadoPedido.Armando || p.ArmandoPorId!=yo.IdUsuario() ||
           p.ArmandoDesde<=DateTimeOffset.UtcNow-TomadoSinActividad ||
           !avance.TryGetValue(incidencia.LineaId,out var linea) || linea.Falta<=0)
            return Conflicto("estado","Revisá el pedido y las unidades pendientes.");
        AuditarPicking(db,yo,p,"Faltante de picking",new {incidencia.LineaId,nota,linea.Falta});
        p.ArmandoDesde=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Detalle(db,p,yo,ct));
    }

    // Reservas derivadas de pedidos tomados y saldos reales. No generan movimientos.
    private sealed class Reservas
    {
        public Dictionary<(Guid Linea,Guid Lugar),decimal> Lineas { get; }=new();
        public Dictionary<(Guid Articulo,Guid Lugar),decimal> Libres { get; }=new();
        public decimal De(Guid linea,Guid lugar)=>Lineas.GetValueOrDefault((linea,lugar));
        public decimal Disponible(Guid linea,Guid articulo,Guid lugar)=>De(linea,lugar)+Libres.GetValueOrDefault((articulo,lugar));
    }

    internal static async Task<Guid[]> LugaresReservados(AppDbContext db, List<Saldo> saldos, CancellationToken ct) =>
        (await Reservar(db, saldos, ct)).Lineas.Where(r => r.Value > 0).Select(r => r.Key.Lugar).Distinct().ToArray();

    private static async Task<Reservas> Reservar(AppDbContext db,List<Saldo> saldos,CancellationToken ct)
    {
        var reservas=new Reservas();
        if(saldos.Count==0) return reservas;
        var ids=saldos.Select(s=>s.ArticuloId).Distinct().ToArray();
        var limite=DateTimeOffset.UtcNow-TomadoSinActividad;
        var lineas=await (from p in db.Pedidos.AsNoTracking()
                          from l in p.Lineas
                          where p.Estado==EstadoPedido.Armando && !p.Cancelado && !p.SalioSinRegistrar &&
                            p.ArmandoPorId!=null && p.ArmandoDesde>limite && l.Vigente && l.Estado==EstadoLinea.Emparejada &&
                            l.ArticuloId!=null && ids.Contains(l.ArticuloId.Value)
                          select new {Pedido=p.Id,l.Id,l.ArticuloId,l.Cantidad,l.DelLocal}).ToListAsync(ct);
        var claves=lineas.Select(l=>l.Pedido.ToString()).Distinct().ToArray();
        // La hora de actividad cambia al escanear. El orden de asignación se mantiene.
        var prioridad=await db.RegistrosAuditoria.Where(r=>r.Entidad=="Pedido" && r.Accion==Asignacion && claves.Contains(r.EntidadId))
            .GroupBy(r=>r.EntidadId).Select(g=>new {g.Key,Inicio=g.Max(r=>r.Id)}).ToDictionaryAsync(g=>g.Key,g=>g.Inicio,ct);
        var retirado=await Preparacion.Retirado(db,lineas.Select(l=>new LineaPedido{Id=l.Id,DelLocal=l.DelLocal}).ToList(),ct);
        var porArticulo=saldos.OrderBy(s=>s.UbicacionId).ToLookup(s=>s.ArticuloId);
        foreach(var s in saldos) reservas.Libres[(s.ArticuloId,s.UbicacionId)]=s.Cantidad;
        foreach(var l in lineas.OrderBy(l=>prioridad.GetValueOrDefault(l.Pedido.ToString())).ThenBy(l=>l.Id))
        {
            var falta=new AvanceLinea(l.Cantidad,retirado.GetValueOrDefault(l.Id)).Falta;
            foreach(var s in porArticulo[l.ArticuloId!.Value])
            {
                if(falta<=0) break;
                var key=(s.ArticuloId,s.UbicacionId);
                var n=Math.Min(falta,reservas.Libres[key]);
                if(n<=0) continue;
                reservas.Lineas[(l.Id,s.UbicacionId)]=n;
                reservas.Libres[key]-=n;
                falta-=n;
            }
        }
        return reservas;
    }
}
