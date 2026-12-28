using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public static partial class StockEndpoints
{
    private static string Rotulo(Articulo a) => $"{a.Codigo} {a.Talle} {a.Color} · {a.Nombre}".Trim();

    private static void NuevoConteo(AppDbContext db,JornadaCiclica j,Guid ubicacion,string lugar,Articulo? a,decimal saldo,bool revisar)
    {
        var l=new ConteoCiclico {JornadaId=j.Id,UbicacionId=ubicacion,Lugar=lugar,ArticuloId=a?.Id,
            Producto=a==null?"Verificar ubicación vacía":Rotulo(a),Saldo=saldo,Recontar=revisar};
        j.Lineas.Add(l);
        db.Add(l);
    }

    private static void Reiniciar(ConteoCiclico l)
    {
        l.Completa=false;
        l.Cantidad=null;
        l.Recontar=true;
        l.ContadaEn=null;
        l.ContadaPor=null;
        l.Usuario=null;
    }

    // La revisión es un cursor del registro de movimientos. Un traslado invalida ambos extremos,
    // incluso si otro movimiento posterior deja el mismo saldo.
    private static async Task<bool> ActualizarCiclo(AppDbContext db,JornadaCiclica j,bool iniciar,CancellationToken ct)
    {
        var revision=await db.Movimientos.MaxAsync(m=>(long?)m.Id,ct)??0;
        if(!iniciar && revision==j.Revision) return false;
        var espacial=j.Criterio is "Sector" or "Mobiliario" or "Ubicación";
        Guid.TryParse(j.Valor,out var clave);
        var lugares=LugaresCiclicos(db);
        if(j.Criterio=="Ubicación") lugares=lugares.Where(u=>u.Id==clave);
        var ids=await lugares.Select(u=>u.Id).ToListAsync(ct);
        var fichas=await Fichas(db,ids,ct);
        if(j.Criterio is "Sector" or "Mobiliario")
        {
            var muebles=await db.Estanterias.Where(e=>e.Activa && e.SectorId==clave).Select(e=>e.Id).ToListAsync(ct);
            ids=fichas.Values.Where(f=>j.Criterio=="Mobiliario"?f.EstanteriaId==clave:
                f.SectorId==clave || (f.EstanteriaId is Guid id && muebles.Contains(id))).Select(f=>f.Id).ToList();
        }
        var saldos=await Saldos.Calcular(db,ids,ct:ct);
        var activos=saldos.Select(s=>s.ArticuloId).Distinct().ToArray();
        var productos=await ArticulosCiclo(db,j.Criterio,j.Valor).AsNoTracking()
            .Where(a=>activos.Contains(a.Id) || (a.UbicacionFijaId!=null && ids.Contains(a.UbicacionFijaId.Value)))
            .ToDictionaryAsync(a=>a.Id,ct);
        var pares=saldos.Where(s=>productos.ContainsKey(s.ArticuloId)).ToDictionary(s=>(s.UbicacionId,s.ArticuloId),s=>s.Cantidad);
        foreach(var a in productos.Values)
            if(a.UbicacionFijaId is Guid fija && ids.Contains(fija)) pares.TryAdd((fija,a.Id),0);
        var tocadas=new HashSet<(Guid,Guid)>();
        if(!iniciar)
        {
            var cambios=await db.Movimientos.Where(m=>m.Id>j.Revision).Select(m=>new {m.ArticuloId,m.DesdeId,m.HaciaId}).ToListAsync(ct);
            foreach(var m in cambios)
            {
                if(m.DesdeId is Guid d) tocadas.Add((d,m.ArticuloId));
                if(m.HaciaId is Guid h) tocadas.Add((h,m.ArticuloId));
            }
        }
        j.Revision=revision;
        var cambio=false;
        var ocupadas=pares.Keys.Select(k=>k.UbicacionId).ToHashSet();
        foreach(var l in j.Lineas.ToArray())
        {
            if(l.ArticuloId is not Guid a)
            {
                if(ocupadas.Contains(l.UbicacionId)) {db.Remove(l);j.Lineas.Remove(l);cambio=true;}
                continue;
            }
            var k=(l.UbicacionId,a);
            pares.Remove(k,out var saldo);
            if(!tocadas.Contains(k) && saldo==l.Saldo) continue;
            Reiniciar(l);
            l.Saldo=saldo;
            cambio=true;
        }
        foreach(var (k,n) in pares)
        {
            NuevoConteo(db,j,k.UbicacionId,fichas[k.UbicacionId].Codigo,productos[k.ArticuloId],n,!iniciar);
            cambio=true;
        }
        if(iniciar && espacial)
            foreach(var id in ids.Where(id=>!ocupadas.Contains(id)))
                NuevoConteo(db,j,id,fichas[id].Codigo,null,0,false);
        return cambio;
    }

    private static async Task<IResult> PasoCiclo(Guid id,PasoCiclico p,AppDbContext db,ClaimsPrincipal yo,CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db,ct);
        var j=await db.JornadasCiclicas.Include(x=>x.Lineas).SingleOrDefaultAsync(x=>x.Id==id,ct);
        if(j==null) return Results.NotFound();
        var gestion=p.Accion is "aprobar" or "recontar" or "asignar" or "cancelar";
        if(gestion?!Gestiona(yo):!Cuenta(yo,j)) return Results.Forbid();
        if(j.Version!=p.Version || j.Estado is "Aprobada" or "Cancelada")
            return Conflicto("version","La jornada cambió. Actualizá antes de continuar.");
        if(p.Nota?.Length>300) return Invalido("nota","Usá hasta 300 caracteres.");
        var l=j.Lineas.Find(x=>x.Id==p.LineaId);
        var accion=p.Accion;
        if(j.Estado!="Programada" && accion is not ("cancelar" or "asignar") && await ActualizarCiclo(db,j,false,ct))
        {
            if(j.Estado!="Pausada") j.Estado="En curso";
            RegistrarCiclo(db,j,yo,"Movimiento concurrente",new {pendientes=j.Lineas.Where(x=>x.Recontar).Select(x=>x.Lugar)});
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return Conflicto("movimiento","Cambió el stock. No se aplicó la acción. Recontá las líneas marcadas.");
        }
        switch(accion)
        {
            case "iniciar" when j.Estado=="Programada":
                if(j.Fecha>HoyLocal()) return Conflicto("fecha","Todavía no llegó la fecha programada.");
                await ActualizarCiclo(db,j,true,ct);
                if(j.Lineas.Count==0) return Conflicto("vacia","No hay ubicaciones para este alcance.");
                j.Estado="En curso";
                break;
            case "asignar" when p.OperarioId is Guid operario:
                var nombre=(await Contadores(db,ct)).GetValueOrDefault(operario);
                if(nombre==null) return Invalido("operario","Seleccioná un operario habilitado.");
                j.OperarioId=operario;
                j.Operario=nombre;
                break;
            case "cancelar": j.Estado="Cancelada"; break;
            case "pausar" when j.Estado=="En curso": j.Estado="Pausada"; break;
            case "reanudar" when j.Estado=="Pausada": j.Estado="En curso"; break;
            case "agregar" when j.Estado=="En curso" && l!=null:
                if(string.IsNullOrWhiteSpace(p.Codigo)) return Invalido("codigo","Indicá el SKU o código de barras.");
                var posibles=await PorCodigo(db,p.Codigo.Trim(),ct);
                var a=posibles.Count==1?posibles[0]:posibles.Find(x=>x.Id==p.ArticuloId);
                if(a==null || !await ArticulosCiclo(db,j.Criterio,j.Valor).AnyAsync(x=>x.Id==a.Id,ct))
                    return Invalido("codigo","Escaneá una variante inequívoca dentro del alcance.");
                if(j.Lineas.Any(x=>x.UbicacionId==l.UbicacionId && x.ArticuloId==a.Id))
                    return Conflicto("duplicada","Ese producto ya figura en la ubicación.");
                if(l.ArticuloId==null) {db.Remove(l);j.Lineas.Remove(l);}
                NuevoConteo(db,j,l.UbicacionId,l.Lugar,a,await Saldos.De(db,l.UbicacionId,a.Id,ct),false);
                break;
            case "parcial" or "contar" when j.Estado=="En curso" && l!=null && !l.Completa:
                if(p.Cantidad is not decimal n || (n!=0 && ErrorCantidad(n)!=null) || (l.ArticuloId==null && n!=0))
                    return Invalido("cantidad","Ingresá una cantidad válida o agregá el producto encontrado.");
                if(!string.IsNullOrEmpty(p.Codigo) && !(await PorCodigo(db,p.Codigo.Trim(),ct)).Any(a=>a.Id==l.ArticuloId))
                    return Conflicto("variante","El código no coincide con la variante.");
                l.Cantidad=n;
                l.Completa=accion=="contar";
                l.Recontar=false;
                l.ContadaEn=DateTimeOffset.UtcNow;
                l.ContadaPor=yo.IdUsuario();
                l.Usuario=yo.FindFirstValue("usuario");
                break;
            case "enviar" when j.Estado=="En curso" && j.Lineas.All(x=>x.Completa):
                j.Estado="En revisión";
                break;
            case "recontar" when j.Estado=="En revisión" && l!=null:
                Reiniciar(l);
                j.Estado="En curso";
                break;
            case "aprobar" when j.Estado=="En revisión" && j.Lineas.All(x=>x.Completa):
                if(j.Lineas.Any(x=>x.Saldo!=x.Cantidad) && string.IsNullOrWhiteSpace(p.Nota))
                    return Invalido("nota","Documentá la diferencia antes de aprobar.");
                var lugares=j.Lineas.Select(x=>x.UbicacionId).Distinct().ToList();
                if(await LugaresCiclicos(db).CountAsync(u=>lugares.Contains(u.Id),ct)!=lugares.Count)
                    return Conflicto("ubicacion","Cambió el plano. Revisá el alcance de la jornada.");
                foreach(var item in j.Lineas.Where(x=>x.ArticuloId!=null))
                {
                    var conteo=new Conteo(item.ArticuloId!.Value,item.UbicacionId,item.Cantidad!.Value,j.Revision,item.Id);
                    db.RegistrosAuditoria.Add(new RegistroAuditoria {
                        Entidad="Articulo",EntidadId=conteo.ArticuloId.ToString(),Accion=AccionConteo,
                        UsuarioId=item.ContadaPor,Usuario=item.Usuario??"",FechaHora=item.ContadaEn!.Value,
                        Descripcion=$"{item.Producto} · {item.Lugar} · {item.Cantidad}",DetalleJson=JsonSerializer.Serialize(conteo,Json)
                    });
                }
                j.Estado="Aprobada";
                if(j.Dias>0)
                {
                    var fecha=j.Fecha;
                    do {fecha=fecha.AddDays(j.Dias);} while(fecha<=HoyLocal());
                    var siguiente=new JornadaCiclica {Criterio=j.Criterio,Valor=j.Valor,Nombre=j.Nombre,Fecha=fecha,
                        Dias=j.Dias,OperarioId=j.OperarioId,Operario=j.Operario};
                    db.JornadasCiclicas.Add(siguiente);
                    RegistrarCiclo(db,siguiente,yo,"Programada por frecuencia",new {anterior=j.Id});
                }
                break;
            default:return Conflicto("estado","Revisá el estado y las líneas pendientes.");
        }
        RegistrarCiclo(db,j,yo,accion,new {p.LineaId,l?.Lugar,l?.Producto,p.Cantidad,p.Nota,p.OperarioId,p.Codigo});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }
}
