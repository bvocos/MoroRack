using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public static partial class PedidosEndpoints
{
    // El picking no es una salida. Solo cuentan los bultos con confirmación vigente.
    internal static async Task<List<(Guid Pedido,Guid Articulo,decimal Cantidad)>> SalidasAbc(
        AppDbContext db,DateTimeOffset desde,DateTimeOffset hasta,CancellationToken ct)
    {
        var pedidos=await db.Pedidos.AsNoTracking().Where(p=>!p.SalioSinRegistrar &&
            ((p.Estado==EstadoPedido.Controlado && p.EmbalajeJson!=null) ||
             (p.Estado==EstadoPedido.Despachado && p.DespachadoEn>=desde)))
            .Include(p=>p.Lineas).ToListAsync(ct);
        var retiradas=await Preparacion.Retirado(db,pedidos.SelectMany(p=>p.Lineas).ToArray(),ct);
        var salidas=new List<(Guid,Guid,decimal)>();
        foreach(var p in pedidos)
        {
            var e=EstadoEmbalaje(p);
            var porArticulo=new Dictionary<Guid,decimal>();
            foreach(var l in p.Lineas)
            {
                if(l.ArticuloId is not Guid id || retiradas.GetValueOrDefault(l.Id)<=0) continue;
                // ABC mide la salida del depósito. El aporte del local no pasó por sus ubicaciones.
                var neto=retiradas[l.Id]-l.DelLocal;
                if(e?.Salidas.Count>0)
                {
                    var bultos=e.Bultos.Where(b=>e.Salidas.ContainsKey(b.Codigo));
                    var anteriores=bultos.Where(b=>e.Salidas[b.Codigo].Fecha<desde).Sum(b=>b.Contenido.GetValueOrDefault(l.Id));
                    var periodo=bultos.Where(b=>e.Salidas[b.Codigo].Fecha>=desde && e.Salidas[b.Codigo].Fecha<=hasta)
                        .Sum(b=>b.Contenido.GetValueOrDefault(l.Id));
                    neto=Math.Min(periodo,neto-anteriores);
                }
                else if(p.Estado!=EstadoPedido.Despachado || p.DespachadoEn>hasta || e?.HistorialSalida.Count>0) continue;
                if(neto>0) porArticulo[id]=porArticulo.GetValueOrDefault(id)+neto;
            }
            salidas.AddRange(porArticulo.Select(a=>(p.Id,a.Key,a.Value)));
        }
        return salidas;
    }
}
