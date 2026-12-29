using Api.Features.Productos.Dux;
using Api.Features.Stock;
using Api.Shared.Permisos;
using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>
/// Lo que dice Dux contra lo que hay en las ubicaciones. Dux descuenta al pagar: antes de comparar se le suma lo pagado que
/// todavía no salió del estante (de un pedido a medio retirar, sólo lo que falta). Lo que «salió sin registrar» ya no está en
/// el estante, así que no se suma. Lo que no se guarda en el depósito no se compara.
/// - Sin ubicar: según Dux tendría que haber más de lo que está ubicado.
/// - Sobrante: hay ubicado más de lo que dice Dux.
/// - Local: lo marcado «Local» no queda sin ubicar: la diferencia está en el local (según Dux, no es un conteo).
/// </summary>
public static class Comparacion
{
    public const int Maximo = 500;

    public sealed record Fila(Guid Id, string Codigo, string Nombre, string? Talle, string? Color, decimal? Dux, decimal Pendiente, decimal Ubicado, bool EnLocal = false)
    {
        /// <summary>Lo que tendría que estar en las ubicaciones. Null si Dux no informa stock.</summary>
        public decimal? Esperado => Dux is { } d ? d + Pendiente : null;
        public decimal? Diferencia => Esperado - Ubicado;
        /// <summary>El código de barras más chico: lo que se muestra en lugar del código de Dux.</summary>
        public string? Barras { get; init; }
        public string? Marca { get; init; }
        public string? Categoria { get; init; }
        public decimal PorDevolver { get; init; }
        public decimal SalidaSinRegistrar { get; init; }
        public decimal? Verificado { get; init; }
        public decimal SinVerificar { get; init; }
        public decimal FaltanteFisico { get; init; }
        public decimal SobranteFisico { get; init; }
        public DateTimeOffset? UltimoConteo { get; init; }
        public DateTimeOffset? UltimaVerificacion { get; init; }
        public string? Nota { get; init; }
        public string? Revision { get; init; }
        public string? Responsable { get; init; }
        public DateTimeOffset? RevisadoEn { get; init; }
        public decimal? PorLocalizar => EnLocal && Diferencia.HasValue ? 0 : Diferencia is decimal d ? Math.Max(0,d-PorDevolver) : null;
        public decimal? ExcesoLocalizado => Diferencia is decimal d ? Math.Max(0,-d-SalidaSinRegistrar) : null;
        public bool ConDiferencia => Diferencia is not 0 || FaltanteFisico+SobranteFisico>0 || PorDevolver+SalidaSinRegistrar>0;
        /// <summary>Lo que está en el local, si está marcado Local y Dux informa stock.</summary>
        public decimal? Local => EnLocal && Diferencia is { } d ? Math.Max(0, d) : null;
        public bool SinUbicar => PorLocalizar > 0;
    }

    private sealed record Transito(decimal PorRetirar, decimal PorDevolver, decimal SalidaSinRegistrar);
    public static async Task<Dictionary<Guid,decimal>> Pendiente(AppDbContext db, CancellationToken ct) =>
        (await MovimientosPendientes(db,ct)).ToDictionary(x=>x.Key,x=>x.Value.PorRetirar);

    private static async Task<Dictionary<Guid, Transito>> MovimientosPendientes(AppDbContext db, CancellationToken ct)
    {
        var pedidos = await db.Pedidos.AsNoTracking().Include(p => p.Lineas)
            .Where(p => p.Estado != EstadoPedido.Despachado || p.SalioSinRegistrar).ToListAsync(ct);
        var lineas = pedidos.SelectMany(p => p.Lineas).Where(l => l.ArticuloId is not null).ToList();
        var retirado = await Preparacion.Retirado(db, lineas, ct);
        var articulos = await Preparacion.Articulos(db, lineas, ct);
        return pedidos.SelectMany(p => p.Lineas.Where(l => l.ArticuloId is not null)
                .Select(l => (Articulo: l.ArticuloId!.Value, p.SalioSinRegistrar,
                    Avance: new AvanceLinea(Preparacion.Requerido(p, l, articulos), retirado.GetValueOrDefault(l.Id)))))
            .GroupBy(x => x.Articulo).ToDictionary(g => g.Key, g => new Transito(
                g.Sum(x => x.SalioSinRegistrar ? 0 : x.Avance.Falta), g.Sum(x => x.Avance.Sobra),
                g.Sum(x => x.SalioSinRegistrar ? x.Avance.Falta : 0)));
    }

    private const string Solicitud = "Reconteo solicitado";
    private const string Resolucion = "Resolución de discrepancia";
    public sealed record RevisionStock(bool Resolver, string? Nota);

    public static async Task<IResult> Revisar(Guid id, RevisionStock pedido, ClaimsPrincipal persona, AppDbContext db, CancellationToken ct)
    {
        if (pedido.Nota?.Trim() is not {Length: > 0 and <= 500} nota)
            return Results.BadRequest(new {title="Indicá el motivo o la resolución en hasta 500 caracteres."});
        var a = await db.Articulos.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==id && !a.NoSeGuarda,ct);
        if (a is null) return Results.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db,ct);
        var anterior = await Revisiones(db).Where(r=>r.EntidadId==id.ToString()).OrderByDescending(r=>r.Id).FirstOrDefaultAsync(ct);
        if (pedido.Resolver != (anterior?.Accion==Solicitud))
            return Results.Conflict(new {title="Cambió el estado del reconteo. Actualizá la comparación."});
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            Accion=pedido.Resolver ? Resolucion : Solicitud, Entidad="Articulo", EntidadId=id.ToString(),
            UsuarioId=persona.IdUsuario(), Usuario=persona.FindFirstValue("usuario")??"", FechaHora=DateTimeOffset.UtcNow,
            Descripcion=a.Visible(),
            DetalleJson=JsonSerializer.Serialize(new {nota, solicitud=pedido.Resolver ? anterior?.Id : null})
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    private static IQueryable<RegistroAuditoria> Revisiones(AppDbContext db) =>
        db.RegistrosAuditoria.AsNoTracking().Where(r=>r.Entidad=="Articulo" && (r.Accion==Solicitud || r.Accion==Resolucion));

    public static async Task<List<Fila>> Calcular(AppDbContext db, CancellationToken ct, Guid? sector = null)
    {
        var pendiente = await MovimientosPendientes(db, ct);
        var saldos = (await Saldos.Calcular(db,ct:ct)).ToLookup(s=>s.ArticuloId);
        var ultimas = new Dictionary<Guid,DateTimeOffset>();
        var conteos = await StockEndpoints.Verificaciones(db,null,ct,ultimas);
        var revisiones = (await Revisiones(db).OrderByDescending(r=>r.Id)
            .Select(r=>new {r.EntidadId,r.Accion,r.Usuario,r.FechaHora,r.DetalleJson}).ToListAsync(ct))
            .DistinctBy(r=>r.EntidadId).ToDictionary(r=>r.EntidadId);
        var ubicaciones = db.Ubicaciones.Where(u=>u.Activa);
        var activas = (await ubicaciones.Select(u=>u.Id).ToListAsync(ct)).ToHashSet();
        HashSet<Guid>? delSector=null;
        if (sector.HasValue)
        {
            var bases = from u in ubicaciones join e in db.Estanterias on u.EstanteriaId equals e.Id
                        where e.SectorId==sector select u.Id;
            delSector = (await bases.Union(db.Contenedores.Where(c=>c.NichoId!=null && bases.Contains(c.NichoId.Value))
                .Select(c=>c.Id)).ToListAsync(ct)).ToHashSet();
        }
        var articulos = await db.Articulos.AsNoTracking().Where(a=>!a.NoSeGuarda)
            .Select(a=>new {a.Id,a.Codigo,a.Nombre,a.Talle,a.Color,a.CodigosBarra,a.Stock,a.EnLocal,a.MarcaLocal,a.CategoriaLocal,a.UbicacionFijaId}).ToListAsync(ct);
        var filas = new List<Fila>();
        foreach (var a in articulos)
        {
            var lugares = saldos[a.Id].ToDictionary(s=>s.UbicacionId,s=>s.Cantidad);
            var medidos = conteos.GetValueOrDefault(a.Id)?.Where(c=>activas.Contains(c.Key)).ToArray() ?? [];
            // El sector elige variantes, nunca se compara un subtotal de sector con todo Dux.
            if (delSector!=null && !lugares.Keys.Any(delSector.Contains) && !medidos.Any(c=>delSector.Contains(c.Key))
                && !(a.UbicacionFijaId is Guid fija && delSector.Contains(fija))) continue;
            var t = pendiente.GetValueOrDefault(a.Id) ?? new Transito(0,0,0);
            var revision = revisiones.GetValueOrDefault(a.Id.ToString());
            var total = lugares.Values.Sum();
            if (total==0 && (a.Stock??0)==0 && medidos.Length==0 && revision==null && t.PorRetirar+t.PorDevolver+t.SalidaSinRegistrar==0) continue;
            var desvios = medidos.Select(c=>c.Value.Cantidad-lugares.GetValueOrDefault(c.Key)).ToArray();
            filas.Add(new Fila(a.Id,a.Codigo,a.Nombre,a.Talle,a.Color,a.Stock,t.PorRetirar,total,a.EnLocal) {
                Barras=NombreArticulo.BarrasMasChico(a.CodigosBarra), Marca=a.MarcaLocal, Categoria=a.CategoriaLocal, PorDevolver=t.PorDevolver, SalidaSinRegistrar=t.SalidaSinRegistrar,
                Verificado=medidos.Length==0 ? null : medidos.Sum(c=>c.Value.Cantidad),
                SinVerificar=total-medidos.Sum(c=>lugares.GetValueOrDefault(c.Key)),
                UltimoConteo=medidos.Max(c=>(DateTimeOffset?)c.Value.FechaHora),
                UltimaVerificacion=ultimas.TryGetValue(a.Id,out var ultima) ? ultima : null,
                Nota=revision==null ? null : JsonSerializer.Deserialize<JsonElement>(revision.DetalleJson).GetProperty("nota").GetString(),
                FaltanteFisico=-desvios.Where(d=>d<0).Sum(), SobranteFisico=desvios.Where(d=>d>0).Sum(),
                Revision=revision?.Accion, Responsable=revision?.Usuario, RevisadoEn=revision?.FechaHora
            });
        }
        return filas;
    }

    /// <summary>
    /// Las diferencias, de la más grande a la más chica. <paramref name="tipo"/>: «sinUbicar», «sobrante» o «sinDato» (Dux
    /// no informa stock). <paramref name="buscar"/> filtra por código, nombre, talle o color.
    /// </summary>
    public static async Task<IResult> Ver(string? tipo, string? buscar, string? marca, string? categoria, Guid? sector,
        bool? exportar, AppDbContext db, CancellationToken ct)
    {
        var todas = await Calcular(db, ct, sector);
        var filas = todas.Where(f=>(marca==null || f.Marca==marca) && (categoria==null || f.Categoria==categoria));
        if (buscar?.Trim() is { Length: > 0 } texto)
            foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                filas = filas.Where(f => SincronizadorDux.Normalizar($"{f.Codigo} {f.Nombre} {f.Talle} {f.Color}").Contains(palabra));
        filas=filas.ToList();
        var resumen = new
        {
            sinUbicar = filas.Count(f => f.PorLocalizar > 0), unidadesSinUbicar = filas.Sum(f=>f.PorLocalizar??0),
            sobrante = filas.Count(f => f.ExcesoLocalizado > 0), unidadesSobrantes = filas.Sum(f=>f.ExcesoLocalizado??0),
            faltantes = filas.Sum(f=>f.FaltanteFisico), sobrantes = filas.Sum(f=>f.SobranteFisico),
            enLocal = filas.Count(f => f.Local > 0), unidadesEnLocal = filas.Sum(f => f.Local ?? 0),
            sinDato = filas.Count(f => f.Diferencia is null), duxNegativo = filas.Count(f => f.Dux < 0),
        };
        IEnumerable<Fila> lista = tipo switch
        {
            "sobrante" => filas.Where(f => f.ExcesoLocalizado > 0),
            "fisico" => filas.Where(f=>f.FaltanteFisico+f.SobranteFisico>0),
            "pendientes" => filas.Where(f=>f.Pendiente+f.PorDevolver+f.SalidaSinRegistrar>0),
            "reconteo" => filas.Where(f=>f.Revision==Solicitud),
            "todas" => filas,
            "diferencias" => filas.Where(f=>f.ConDiferencia),
            "sinDato" => filas.Where(f => f.Diferencia is null),
            "local" => filas.Where(f => f.Local > 0),
            _ => filas.Where(f => f.SinUbicar),
        };
        if (exportar==true) lista=lista.Where(f=>f.ConDiferencia);
        var ordenada = lista.OrderByDescending(f => Math.Abs(f.Diferencia ?? f.Ubicado)).ThenBy(f => f.Codigo, StringComparer.Ordinal).ToList();
        return Results.Ok(new
        {
            resumen, total = ordenada.Count,
            sincronizacion=await db.SincronizacionesDux.Where(s=>s.Estado==EstadoSincronizacion.Exitosa).MaxAsync(s=>s.Fin,ct),
            sectores=await db.Sectores.OrderBy(s=>s.Nombre).Select(s=>new {s.Id,s.Nombre}).ToListAsync(ct),
            marcas=todas.Select(f=>f.Marca).Append(marca).OfType<string>().Distinct().Order(),
            categorias=todas.Select(f=>f.Categoria).Append(categoria).OfType<string>().Distinct().Order(),
            filas = ordenada.Take(exportar==true ? ordenada.Count : Maximo),
        });
    }
}
