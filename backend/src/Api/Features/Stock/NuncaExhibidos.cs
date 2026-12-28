using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

/// <summary>
/// Los productos con stock que nunca pasaron por el local. Se agrupa por código: si se exhibió un talle o un color, el modelo
/// cuenta como exhibido. Lo que pasó al local queda en <see cref="Articulo.PrimeraVezLocal"/> y <see cref="Articulo.UltimaVezLocal"/>,
/// que no se borran al quitar la marca; lo anterior se completó desde la auditoría, así que hay registro desde la primera entrada
/// de la auditoría.
/// </summary>
public static class NuncaExhibidos
{
    /// <summary>
    /// Completa la primera y la última vez desde la auditoría: cada marca «Local» puesta a mano, guardada en el LOCAL o pasada
    /// al local. Lo deshecho no cuenta. Lo usa la migración y se puede volver a correr: sólo completa lo vacío o lo más viejo.
    /// </summary>
    public const string SqlCompletar = """
        UPDATE "Articulos" a SET
            "PrimeraVezLocal" = LEAST(COALESCE(a."PrimeraVezLocal", r."Primera"), r."Primera"),
            "UltimaVezLocal" = GREATEST(COALESCE(a."UltimaVezLocal", r."Ultima"), r."Ultima")
        FROM (
            -- Se repasan en orden las marcas vigentes: cuenta cada entrada al local (de sin marca a marcado). Una marca sobre algo
            -- que ya estaba no es una entrada, salvo que lo que lo había puesto se haya deshecho. Lo de antes del primer registro
            -- sale de su «antes».
            SELECT e."EntidadId", min(e."FechaHora") AS "Primera", max(e."FechaHora") AS "Ultima"
            FROM (
                SELECT v.*, lag(v."Ahora") OVER (PARTITION BY v."EntidadId" ORDER BY v."Id") AS "Previo"
                FROM (
                    SELECT m."EntidadId", m."Id", m."FechaHora",
                        m."DetalleJson" LIKE '%"ahora":true%' AS "Ahora",
                        first_value(m."DetalleJson" LIKE '%"antes":true%') OVER (PARTITION BY m."EntidadId" ORDER BY m."Id") AS "Base",
                        -- Una lectura de «Guardar en el LOCAL» deshecha fue un error: no cuenta.
                        NOT (m."Accion" = 'Guardado en el local' AND EXISTS (
                            SELECT 1 FROM "RegistrosAuditoria" d
                            WHERE d."Entidad" = 'Articulo' AND d."EntidadId" = m."EntidadId" AND d."Accion" = 'Deshecho: guardado en el local'
                              AND position(substring(m."DetalleJson" from '"idLectura":"[0-9a-fA-F-]+"') in d."DetalleJson") > 0))
                        -- Un «Pasar al local» cuyo retiro se deshizo tampoco cuenta.
                        AND NOT (m."Accion" = 'Pasó al local' AND EXISTS (
                            SELECT 1 FROM "Movimientos" mo JOIN "Movimientos" dd ON dd."DeshaceId" = mo."Id"
                            WHERE mo."IdLectura" IS NOT NULL AND position('"idLectura":"' || mo."IdLectura"::text || '"' in m."DetalleJson") > 0)) AS "Vale"
                    FROM "RegistrosAuditoria" m
                    WHERE m."Entidad" = 'Articulo' AND m."Accion" IN ('Cambio', 'Guardado en el local', 'Pasó al local')
                      AND m."DetalleJson" LIKE '%"EnLocal"%'
                ) v
                WHERE v."Vale"
            ) e
            WHERE e."Ahora" AND NOT COALESCE(e."Previo", e."Base")
            GROUP BY e."EntidadId"
        ) r
        WHERE a."Id"::text = r."EntidadId";
        UPDATE "Articulos" SET "PrimeraVezLocal" = COALESCE("EnLocalDesde", now()), "UltimaVezLocal" = COALESCE("EnLocalDesde", now())
        WHERE "EnLocal" AND "PrimeraVezLocal" IS NULL;
        """;

    public static void Mapear(RouteGroupBuilder grupo) => grupo.MapGet("/nunca-exhibidos", Listar).RequerirPermiso("stock.ver");

    private static async Task<IResult> Listar(string? buscar, string? marca, string? categoria, AppDbContext db, CancellationToken ct)
    {
        var activos = db.Articulos.AsNoTracking().Where(a => a.Activo && !a.NoSeGuarda);
        // Los códigos que alguna vez se exhibieron, en cualquier talle o color.
        var exhibidos = activos.Where(a => a.EnLocal || a.PrimeraVezLocal != null).Select(a => a.Codigo);
        var consulta = activos.Where(a => !exhibidos.Contains(a.Codigo));
        var texto = buscar?.Trim() ?? "";
        if (texto.Length > 200) texto = texto[..200];
        if (texto.Length > 0)
        {
            var porBarras = consulta.Where(a => a.CodigosBarra.Contains(texto));
            var codigos = await porBarras.Select(a => a.Codigo).Distinct().ToListAsync(ct);
            if (codigos.Count > 0) consulta = consulta.Where(a => codigos.Contains(a.Codigo));
            else
                foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    consulta = consulta.Where(a => a.Busqueda.Contains(palabra));
        }
        var filtros = await consulta.Select(a => new { a.MarcaLocal, a.CategoriaLocal }).Distinct().ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(marca)) consulta = consulta.Where(a => a.MarcaLocal == marca);
        if (!string.IsNullOrWhiteSpace(categoria)) consulta = consulta.Where(a => a.CategoriaLocal == categoria);
        var articulos = await consulta.OrderBy(a => a.Codigo).ThenBy(a => a.Talle).ThenBy(a => a.Color).Take(20000).ToListAsync(ct);

        var ids = articulos.Select(a => a.Id).ToArray();
        var saldos = (await Saldos.Calcular(db, articulos: ids, ct: ct)).Where(s => s.Cantidad > 0).ToList();
        var fichas = await StockEndpoints.Fichas(db, saldos.Select(s => s.UbicacionId).Distinct(), ct);
        var donde = saldos.ToLookup(s => s.ArticuloId);
        object Ubicaciones(IEnumerable<(Guid UbicacionId, decimal Cantidad)> s) => s.GroupBy(x => x.UbicacionId)
            .Select(g => new { id = g.Key, codigo = fichas[g.Key].Codigo, cantidad = g.Sum(x => x.Cantidad) })
            .OrderBy(u => u.codigo, StringComparer.Ordinal).ToList();

        var modelos = articulos.GroupBy(a => a.Codigo).Select(g =>
        {
            var variantes = g.Select(a => new
            {
                a,
                dux = a.Stock ?? 0,
                ubicado = donde[a.Id].Sum(s => s.Cantidad),
                saldos = donde[a.Id].Select(s => (s.UbicacionId, s.Cantidad)).ToList(),
            }).Where(v => v.dux > 0 || v.ubicado > 0).ToList();
            return new { g.Key, variantes };
        }).Where(m => m.variantes.Count > 0).Select(m => new
        {
            codigo = m.Key,
            nombre = m.variantes[0].a.Nombre,
            marca = m.variantes[0].a.MarcaLocal,
            categoria = m.variantes[0].a.CategoriaLocal,
            cantidad = m.variantes.Sum(v => v.dux),
            ubicado = m.variantes.Sum(v => v.ubicado),
            ubicaciones = Ubicaciones(m.variantes.SelectMany(v => v.saldos)),
            variantes = m.variantes.Select(v => new { articulo = StockEndpoints.Datos(v.a), v.dux, v.ubicado, ubicaciones = Ubicaciones(v.saldos) }).ToList(),
        }).OrderByDescending(m => m.cantidad).ThenBy(m => m.codigo, StringComparer.Ordinal).ToList();

        var registroDesde = await db.RegistrosAuditoria.AsNoTracking().MinAsync(r => (DateTimeOffset?)r.FechaHora, ct);
        return Results.Ok(new
        {
            registroDesde,
            total = modelos.Count,
            modelos,
            marcas = filtros.Select(f => f.MarcaLocal).OfType<string>().Distinct().Order().ToList(),
            categorias = filtros.Select(f => f.CategoriaLocal).OfType<string>().Distinct().Order().ToList(),
        });
    }
}
