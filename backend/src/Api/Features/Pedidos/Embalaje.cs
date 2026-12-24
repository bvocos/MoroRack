using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record PedidoControl(string? Codigo, string? Accion=null, Guid? IdLectura=null, int? Version=null,
    string? Bulto=null, Guid? LineaId=null, decimal? Cantidad=null, string? Nota=null);

public static partial class PedidosEndpoints
{
    private sealed class Bulto
    {
        public string Codigo { get; init; } = "B"+Guid.NewGuid().ToString("N")[..18].ToUpperInvariant();
        public Dictionary<Guid,decimal> Contenido { get; init; } = [];
    }

    private sealed class Embalaje
    {
        public DateTimeOffset Inicio { get; init; } = DateTimeOffset.UtcNow;
        public DateTimeOffset Actualizado { get; set; }
        public string Operario { get; set; } = "";
        public bool Pausado { get; set; }
        public int Version { get; set; }
        public ZonaSalida? Zona { get; set; }
        public string? IncidenciaSalida { get; set; }
        public Dictionary<string,Salida> Salidas { get; init; } = [];
        public List<EventoSalida> HistorialSalida { get; init; } = [];
        public List<Bulto> Bultos { get; init; } = [new()];
        public List<string> Incidencias { get; init; } = [];
        public Dictionary<Guid,PedidoControl> Lecturas { get; init; } = [];
        public Dictionary<Guid,string> Rechazos { get; init; } = [];
        public object Vista() => new {Inicio,Actualizado,Operario,Pausado,Version,Bultos,Incidencias};
    }

    private static Embalaje? EstadoEmbalaje(Pedido p)
    {
        if(p.EmbalajeJson!=null) return JsonSerializer.Deserialize<Embalaje>(p.EmbalajeJson,Json);
        if(p.Estado!=EstadoPedido.Armado) return null;
        // Los controles parciales anteriores se conservan en el primer bulto al continuar.
        var estado=new Embalaje();
        estado.Bultos[0]=new Bulto { Codigo="B"+p.Id.ToString("N")[..18].ToUpperInvariant() };
        foreach(var l in p.Lineas.Where(l=>l.Controlado>0)) estado.Bultos[0].Contenido[l.Id]=l.Controlado;
        return estado;
    }

    private static async Task<IResult> Controlar(Guid id, PedidoControl c, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var accion=c.Accion??"leer";
        var codigo=c.Codigo?.Trim()??"";
        var nota=c.Nota?.Trim()??"";
        if(accion is "manual" or "resolver" or "quitar" && !yo.HasClaim(Autorizacion.ClaimPermiso,"pedidos.resolvercontrol"))
            return Results.Forbid();
        if(c.Version<0 || c.IdLectura==Guid.Empty || (c.Accion!=null && (c.Version==null || c.IdLectura==null)))
            return Invalido("version","Actualizá el pedido antes de continuar.");
        if(accion=="leer" && codigo.Length is 0 or >100) return Invalido("codigo","Escaneá un producto.");
        if(accion is "resolver" or "incidencia" && nota.Length is 0 or >300) return Invalido("nota","Explicá el motivo en hasta 300 caracteres.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db,ct);
        if(await Buscar(db,id,ct) is not { } p) return Results.NotFound();
        var estado=EstadoEmbalaje(p);
        if(c.IdLectura is Guid lectura && estado!=null && estado.Lecturas.TryGetValue(lectura,out var previa))
        {
            if(previa!=c) return Conflicto("lecturaRepetida","Lectura ya utilizada.");
            if(estado.Rechazos.TryGetValue(lectura,out var motivo)) return Conflicto("noCoincide",motivo);
            return Results.Ok(await Detalle(db,p,yo,ct));
        }
        if(p.Cancelado || p.SalioSinRegistrar || p.Estado!=EstadoPedido.Armado || estado==null)
            return Conflicto("estado","El pedido no está disponible para embalar.");
        if(c.Version!=null && c.Version!=estado.Version) return Conflicto("cambio","El control cambió. Revisá el bulto antes de repetir.");
        if(estado.Pausado && accion!="continuar") return Conflicto("estado","Reanudá el embalaje.");
        var avance=await Preparacion.Avance(db,p,ct);
        if(!Preparacion.Completo(p,avance) || avance.Values.Any(a=>a.Sobra>0))
            return Conflicto("cambio","El picking cambió. Revisá los retiros antes de embalar.");
        var bulto=c.Bulto==null
            ? estado.Bultos[^1] : estado.Bultos.Find(b=>b.Codigo==c.Bulto);
        if(bulto==null) return Conflicto("cambio","El bulto ya no existe.");
        string? problema=null;
        Guid? lineaId=c.LineaId;
        decimal? cantidad=null;
        switch(accion)
        {
            case "pausar": estado.Pausado=true; break;
            case "continuar": estado.Pausado=false; break;
            case "nuevo":
                if(estado.Bultos.Any(b=>b.Contenido.Count==0)) return Invalido("bulto","Primero completá el bulto vacío.");
                estado.Bultos.Add(bulto=new Bulto());
                break;
            case "eliminar":
                if(estado.Bultos.Count==1 || bulto.Contenido.Count>0) return Invalido("bulto","Solo se puede quitar un bulto adicional vacío.");
                estado.Bultos.Remove(bulto);
                break;
            case "incidencia": estado.Incidencias.Add(nota); break;
            case "resolver":
                if(estado.Incidencias.Count==0) return Invalido("nota","No hay incidencias abiertas.");
                estado.Incidencias.Clear();
                break;
            case "leer":
            case "manual":
            case "quitar":
            {
                var leer=accion=="leer";
                var candidatos=leer ? await ArticulosDelCodigo(db,codigo,ct) : null;
                var linea=p.Lineas.Where(l=>l.ArticuloId!=null && avance[l.Id].Retirado>0 &&
                    (leer ? candidatos!.Count==1 && candidatos.Contains(l.ArticuloId.Value) : l.Id==c.LineaId))
                    .OrderByDescending(l=>avance[l.Id].Retirado-l.Controlado).FirstOrDefault();
                if(linea==null)
                {
                    problema=candidatos?.Count>1 ? "Código compartido. Escaneá la variante exacta." : $"«{codigo}» no es de este pedido: sacalo del paquete.";
                    break;
                }
                lineaId=linea.Id;
                var falta=avance[linea.Id].Retirado-linea.Controlado;
                var n=leer ? Math.Min(1,falta) : c.Cantidad??0;
                if(!leer && (n<=0 || decimal.Round(n,3)!=n)) return Invalido("cantidad","Ingresá una cantidad positiva con hasta tres decimales.");
                if(accion!="quitar" && (falta<=0 || n>falta))
                {
                    problema=$"«{linea.Sku}» excede lo retirado. Quedan {falta:0.###} por controlar.";
                    break;
                }
                cantidad=accion=="quitar" ? -n : n;
                var total=bulto.Contenido.GetValueOrDefault(linea.Id)+cantidad.Value;
                if(total<0) return Invalido("cantidad","El bulto no contiene esa cantidad.");
                if(total==0) bulto.Contenido.Remove(linea.Id);
                else bulto.Contenido[linea.Id]=total;
                linea.Controlado+=cantidad.Value;
                break;
            }
            case "finalizar": break;
            default: return Invalido("accion","Acción de embalaje inválida.");
        }

        var completo=p.Lineas.All(l=>l.Controlado==avance[l.Id].Retirado &&
            l.Controlado==estado.Bultos.Sum(b=>b.Contenido.GetValueOrDefault(l.Id)));
        if(accion=="finalizar")
        {
            if(!completo) problema="Hay unidades retiradas pendientes de controlar.";
            else if(estado.Bultos.Any(b=>b.Contenido.Count==0)) return Invalido("bulto","Quitá o completá los bultos vacíos.");
            else if(estado.Incidencias.Count!=0) return Conflicto("incidencias","Un encargado debe resolver las incidencias.");
        }
        if(problema!=null && !estado.Incidencias.Contains(problema)) estado.Incidencias.Add(problema);
        if(completo && problema==null && estado.Incidencias.Count==0 && (accion=="finalizar" || c.Accion==null)
            && estado.Bultos.All(b=>b.Contenido.Count!=0))
        {
            var mismo=p.ArmadoPorId==yo.IdUsuario();
            (p.Estado,p.ControladoPorId,p.ControladoPor,p.ControladoEn,p.ControloQuienArmo)=
                (EstadoPedido.Controlado,yo.IdUsuario(),Nombre(yo),DateTimeOffset.UtcNow,mismo);
            if(mismo) AuditarPicking(db,yo,p,"Controló lo que armó",new {p.Numero});
        }
        estado.Actualizado=DateTimeOffset.UtcNow;
        estado.Operario=Nombre(yo);
        estado.Version++;
        if(c.IdLectura is Guid key) estado.Lecturas[key]=c;
        if(c.IdLectura is Guid rechazo && problema!=null) estado.Rechazos[rechazo]=problema;
        p.EmbalajeJson=JsonSerializer.Serialize(estado,Json);
        AuditarPicking(db,yo,p,"Embalaje · "+accion,new {bulto.Codigo,lineaId,cantidad,nota,problema,estado.Version,c.IdLectura});
        try { await db.SaveChangesAsync(ct); }
        catch(DbUpdateConcurrencyException) { return Conflicto("cambio","El pedido cambió. Actualizá el control."); }
        await tx.CommitAsync(ct);
        if(problema!=null) return Conflicto("noCoincide",problema);
        return Results.Ok(await Detalle(db,p,yo,ct));
    }
}
