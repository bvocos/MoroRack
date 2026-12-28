using Api.Features.Pedidos;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public static class RotacionAbc
{
    public static bool Valido(PlanAbc p) => p.Dias is >=1 and <=3650 && p.Metrica is "Unidades" or "Salidas"
        && p.HastaA>0 && p.HastaA<p.HastaB && p.HastaB<100 && p.Minimo is >=1 and <=10000 && p.CadaDias is >=0 and <=365;

    public static bool Vencido(PlanAbc p,DateTimeOffset hoy) =>
        p.CadaDias>0 && p.Calculado?.AddDays(p.CadaDias)<=hoy;

    // El grupo que cruza un umbral conserva la clase de inicio. Los empates nunca se separan.
    public static void Clasificar(IEnumerable<ResultadoAbc> filas,PlanAbc plan)
    {
        var validas=new List<ResultadoAbc>();
        foreach(var f in filas)
        {
            f.Clase=null;
            if(f.Salidas>=plan.Minimo && f.Unidades>0) validas.Add(f);
        }
        decimal Peso(ResultadoAbc f)=>plan.Metrica=="Salidas"?f.Salidas:f.Unidades;
        var total=validas.Sum(Peso);
        decimal suma=0;
        foreach(var grupo in validas.GroupBy(Peso).OrderByDescending(g=>g.Key))
        {
            var clase=suma*100<total*plan.HastaA?"A":suma*100<total*plan.HastaB?"B":"C";
            foreach(var fila in grupo) fila.Clase=clase;
            suma+=grupo.Key*grupo.Count();
        }
    }

    public static int FrecuenciaSku(IEnumerable<Guid> pedidos,int retirosDirectos) =>
        retirosDirectos+pedidos.Distinct().Count();

    internal static async Task Calcular(AppDbContext db,PlanAbc plan,DateTimeOffset ahora,CancellationToken ct)
    {
        var desde=ahora.AddDays(-plan.Dias);
        var retiros=await db.Movimientos.Where(m=>m.FechaHora>=desde && m.FechaHora<=ahora &&
            m.Motivo==MotivoMovimiento.Retirar && m.DesdeId!=null && m.HaciaId==null && m.LineaPedidoId==null &&
            !db.Movimientos.Any(x=>x.DeshaceId==m.Id))
            .GroupBy(m=>m.ArticuloId).Select(g=>new {Id=g.Key,Unidades=g.Sum(m=>m.Cantidad),Salidas=g.Count()})
            .ToDictionaryAsync(x=>x.Id,ct);
        var pedidos=(await PedidosEndpoints.SalidasAbc(db,desde,ahora,ct)).ToLookup(x=>x.Articulo);
        var articulos=await db.Articulos.Where(a=>a.Activo && !a.NoSeGuarda)
            .Select(a=>new {a.Id,a.Codigo,a.Nombre,a.Talle,a.Color}).OrderBy(a=>a.Id).ToListAsync(ct);
        var previos=await db.ResultadosAbc.ToDictionaryAsync(r=>r.Id,ct);
        foreach(var fila in previos.Values) fila.Vigente=false;
        ResultadoAbc Fila(string id,string sku,string nombre,Guid? articulo)
        {
            if(!previos.TryGetValue(id,out var f))
            {
                f=new ResultadoAbc {Id=id,ArticuloId=articulo};
                db.ResultadosAbc.Add(f);
                previos.Add(id,f);
            }
            f.Sku=sku;
            f.Nombre=nombre;
            f.Vigente=true;
            f.Unidades=0;
            f.Salidas=0;
            return f;
        }
        foreach(var grupo in articulos.GroupBy(a=>a.Codigo))
        {
            var sku=Fila("S:"+grupo.Key,grupo.Key,grupo.First().Nombre,null);
            var despachos=new List<Guid>();
            foreach(var a in grupo)
            {
                var f=Fila("V:"+a.Id,a.Codigo,$"{a.Nombre} {a.Talle} {a.Color}".Trim(),a.Id);
                if(retiros.TryGetValue(a.Id,out var m))
                {
                    f.Unidades=m.Unidades;
                    f.Salidas=m.Salidas;
                    sku.Salidas+=m.Salidas;
                }
                foreach(var pedido in pedidos[a.Id])
                {
                    f.Unidades+=pedido.Cantidad;
                    f.Salidas++;
                    despachos.Add(pedido.Pedido);
                }
                sku.Unidades+=f.Unidades;
            }
            sku.Salidas=FrecuenciaSku(despachos,sku.Salidas);
        }
        foreach(var nivel in previos.Values.Where(f=>f.Vigente).GroupBy(f=>f.ArticuloId.HasValue))
            Clasificar(nivel,plan);
        plan.Calculado=ahora;
        plan.Version++;
    }

    internal static async Task<Dictionary<Guid,string?>> Clases(AppDbContext db,List<Guid> ids,CancellationToken ct)
    {
        var q=db.ResultadosAbc.AsNoTracking().Where(x=>x.Vigente);
        return await q.Where(x=>x.ArticuloId!=null && ids.Contains(x.ArticuloId.Value))
            .Select(x=>new {Id=x.ArticuloId!.Value,Clase=x.Excepcion ??
                q.Where(s=>s.Id=="S:"+x.Sku).Select(s=>s.Excepcion).FirstOrDefault() ?? x.Clase})
            .ToDictionaryAsync(x=>x.Id,x=>x.Clase,ct);
    }
}
