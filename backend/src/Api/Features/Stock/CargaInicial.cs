using Api.Features.Deposito;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

/// <summary>
/// La carga inicial: ubicar en MoroRack todo lo que hay en el depósito. La lista de lo que falta ubicar y la búsqueda salen
/// del servidor con páginas (son más de 21.000 artículos), y el selector de ubicaciones lee el plano sin pedir permiso de editarlo.
/// </summary>
public static class CargaInicial
{
    public const int PorPaginaMaximo = 100;

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/carga", Listar).RequerirPermiso("stock.ver");
        grupo.MapGet("/carga/avance", Avance).RequerirPermiso("stock.ver");
        // Quien guarda, mueve o retira elige la ubicación en el plano: lo ve aunque no tenga «deposito.ver», y nunca lo edita.
        grupo.MapGet("/plantas", PlantasEndpoints.Listar).RequerirPermiso("stock.ver");
        grupo.MapGet("/plano", Plano).RequerirPermiso("stock.mover");
        // El frente de un mueble con lo que tiene: también para ver dónde está cada producto de un pedido (sólo lectura).
        grupo.MapGet("/lugares", Lugares).RequerirPermiso("stock.ver");
    }

    /// <summary>Lo mínimo de cada artículo para calcular lo que falta: así entran los 21.000 sin cargar todo.</summary>
    private sealed record Candidato(Guid Id, string Codigo, string Nombre, string? Talle, string? Color, decimal? Stock, bool EnLocal, bool NoSeGuarda)
    {
        public Articulo Articulo() => new() { Id = Id, Codigo = Codigo, Nombre = Nombre, Talle = Talle, Color = Color, Stock = Stock, EnLocal = EnLocal, NoSeGuarda = NoSeGuarda };
    }

    /// <summary>
    /// <paramref name="lista"/>: «faltan» (lo que Dux dice que hay y no tiene lugar, sin los del local ni los que no se guardan),
    /// «todos» (la búsqueda: cada variante con lo que dice Dux y lo que falta), «local» y «noSeGuarda» (los marcados, también
    /// los que Dux ya no habilita, para poder desmarcarlos) o «sugeridos» (candidatos a «no se guarda» por el nombre: envío,
    /// servicio, flete; sólo se sugieren, los confirma una persona). <paramref name="buscar"/>: nombre, SKU, talle o
    /// color, sin importar acentos ni mayúsculas; un código de barras exacto también sirve. <paramref name="orden"/>: «falta» (de
    /// más a menos, el de entrada), «nombre» o «codigo».
    /// </summary>
    /// <param name="hasta">En «Falta ubicar»: sólo los que tienen hasta esa cantidad por ubicar (los pocos, para mandarlos al local).</param>
    private static async Task<IResult> Listar(string? buscar, string? lista, string? orden, int? pagina, int? porPagina, decimal? hasta, AppDbContext db, CancellationToken ct)
    {
        var tamano = Math.Clamp(porPagina ?? 50, 1, PorPaginaMaximo);
        var numero = Math.Clamp(pagina ?? 1, 1, 100_000);
        var faltan = lista is not ("todos" or "local" or "noSeGuarda" or "sugeridos");
        var consulta = db.Articulos.AsNoTracking();
        consulta = lista switch
        {
            "todos" => consulta.Where(a => a.Activo),
            "local" => consulta.Where(a => a.EnLocal),
            "noSeGuarda" => consulta.Where(a => a.NoSeGuarda),
            "sugeridos" => consulta.Where(a => a.Activo && !a.NoSeGuarda && !a.EnLocal
                && (a.Busqueda.Contains("envio") || a.Busqueda.Contains("servicio") || a.Busqueda.Contains("flete"))),
            _ => consulta.Where(a => a.Activo && !a.NoSeGuarda && !a.EnLocal && a.Stock != null),
        };
        var texto = buscar?.Trim() ?? "";
        if (texto.Length > 200) texto = texto[..200];
        if (texto.Length > 0)
        {
            var porBarras = consulta.Where(a => a.CodigosBarra.Contains(texto));
            if (await porBarras.AnyAsync(ct)) consulta = porBarras;
            else
                foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    consulta = consulta.Where(a => a.Busqueda.Contains(palabra));
        }
        var candidatos = await consulta.Select(a => new Candidato(a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.Stock, a.EnLocal, a.NoSeGuarda)).ToListAsync(ct);
        // Con la lista entera, lo ubicado se suma una vez para todos (más rápido que filtrar 21.000 Id).
        var existencias = await Existencias.De(db, candidatos.Select(c => c.Articulo()), ct, todos: candidatos.Count > 2000);
        var filas = candidatos.Select(c => (c, e: existencias[c.Id]));
        if (faltan) filas = filas.Where(x => x.e.Falta > 0);
        if (faltan && hasta is > 0) filas = filas.Where(x => x.e.Falta <= hasta);
        filas = orden switch
        {
            "nombre" => filas.OrderBy(x => x.c.Nombre).ThenBy(x => x.c.Codigo, StringComparer.Ordinal).ThenBy(x => x.c.Talle).ThenBy(x => x.c.Color),
            "codigo" => filas.OrderBy(x => x.c.Codigo, StringComparer.Ordinal).ThenBy(x => x.c.Talle).ThenBy(x => x.c.Color),
            _ => filas.OrderByDescending(x => x.e.Falta).ThenBy(x => x.c.Nombre).ThenBy(x => x.c.Codigo, StringComparer.Ordinal).ThenBy(x => x.c.Talle),
        };
        var todas = filas.ToList();
        var pag = todas.Skip((numero - 1) * tamano).Take(tamano).ToList();
        var ids = pag.Select(x => x.c.Id).ToList();
        var completos = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var fijas = completos.Values.Select(a => a.UbicacionFijaId).OfType<Guid>().Distinct().ToList();
        var codigosFijas = await db.Ubicaciones.AsNoTracking().Where(u => fijas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Codigo, ct);
        return Results.Ok(new
        {
            total = todas.Count,
            pagina = numero,
            porPagina = tamano,
            articulos = pag.Select(x => new
            {
                articulo = StockEndpoints.Datos(completos[x.c.Id], completos[x.c.Id].UbicacionFijaId is { } f ? codigosFijas.GetValueOrDefault(f) : null),
                x.e.Ubicado, x.e.Pendiente, x.e.Falta, x.e.Sobrante, local = x.e.DatosLocal(),
            }),
        });
    }

    /// <summary>
    /// Cuánto se avanzó: productos y unidades ubicados en el depósito, en el local (según Dux) y por ubicar. Cuenta lo activo que
    /// se guarda; un mismo producto puede estar a la vez ubicado y en el local.
    /// </summary>
    private static async Task<IResult> Avance(AppDbContext db, CancellationToken ct)
    {
        var candidatos = await db.Articulos.AsNoTracking().Where(a => a.Activo && !a.NoSeGuarda)
            .Select(a => new Candidato(a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.Stock, a.EnLocal, a.NoSeGuarda)).ToListAsync(ct);
        var existencias = (await Existencias.De(db, candidatos.Select(c => c.Articulo()), ct, todos: true)).Values.ToList();
        return Results.Ok(new
        {
            ubicados = new { productos = existencias.Count(e => e.Ubicado > 0), unidades = existencias.Where(e => e.Ubicado > 0).Sum(e => e.Ubicado) },
            enLocal = new { productos = existencias.Count(e => e.Local > 0), unidades = existencias.Sum(e => e.Local ?? 0), marcados = existencias.Count(e => e.EnLocal) },
            porUbicar = new { productos = existencias.Count(e => e.Falta > 0), unidades = existencias.Sum(e => e.Falta) },
        });
    }

    /// <summary>
    /// El plano para elegir dónde guardar, con las ubicaciones activas por Id. La de cada sector trae su <c>sectorId</c>: en el 3D
    /// se elige tocando el piso del sector. Las que tienen algo guardado van marcadas.
    /// </summary>
    private static async Task<IResult> Plano(Guid? plantaId, Guid? articuloId, AppDbContext db, CancellationToken ct)
    {
        await using var lectura = articuloId.HasValue
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct) : null;
        var documento = await PlanoEndpoints.Documento(db, ct, plantaId);
        var ubicaciones = await (from u in db.Ubicaciones.AsNoTracking().Where(u => u.Activa && u.PlantaId == (plantaId ?? Api.Shared.Database.Plano.IdUnico))
                                 join z in db.Zonas.AsNoTracking() on u.ZonaId equals z.Id into zs
                                 from z in zs.DefaultIfEmpty()
                                 orderby u.Codigo
                                 select new { u.Id, u.Codigo, u.EsContenedor, u.EstanteriaId, u.ZonaId, sectorId = z == null ? null : z.SectorId, u.Nivel, u.Posicion, u.CaraB }).ToListAsync(ct);
        if (articuloId is Guid id)
        {
            var saldos = await Saldos.Calcular(db, ct: ct);
            var delPiso = ubicaciones.Select(u => u.Id).ToHashSet();
            var reservadas = (await Api.Features.Pedidos.PedidosEndpoints.LugaresReservados(db, saldos, ct)).Where(delPiso.Contains).ToArray();
            saldos.RemoveAll(s => !delPiso.Contains(s.UbicacionId));
            var ids = saldos.Select(s => s.ArticuloId).Append(id).Distinct().ToList();
            var productos = await db.Articulos.Where(a => ids.Contains(a.Id))
                .Select(a => new { a.Id, a.Codigo, a.MarcaLocal, a.CategoriaLocal, a.UbicacionFijaId, a.Activo, a.NoSeGuarda }).ToListAsync(ct);
            var fijas = await db.Articulos.Where(a => a.Activo && !a.NoSeGuarda && a.Id != id && a.UbicacionFijaId != null)
                .Select(a => a.UbicacionFijaId!.Value).Distinct().ToListAsync(ct);
            fijas.RemoveAll(x => !delPiso.Contains(x));
            var medidas = await db.MedidasArticulos.Where(m => ids.Contains(m.Id))
                .Select(m => new { m.Id, m.Ancho, m.Alto, m.Fondo, m.PesoKg, m.Origen, m.Giro, m.Capas }).ToListAsync(ct);
            var abc = await RotacionAbc.Clases(db, ids, ct);
            await lectura!.CommitAsync(ct);
            return Results.Ok(new { documento, ubicaciones, saldos, medidas, fijas, reservadas, productos, abc });
        }
        var ocupadas = await Saldos.Ocupadas(db, ct);
        return Results.Ok(new { documento, ubicaciones = ubicaciones.Select(u => new { u.Id, u.Codigo, u.EstanteriaId, u.ZonaId, u.sectorId, u.Nivel, u.Posicion, u.CaraB, ocupada = ocupadas.Contains(u.Id) }) });
    }

    /// <summary>
    /// Las ubicaciones de un mueble con lo que hay en cada una: el frente que se abre al tocarlo. Un nicho con contenedores no
    /// admite stock suelto: en su lugar van sus contenedores (con <c>dentroDe</c>, el código del nicho).
    /// </summary>
    private static async Task<IResult> Lugares(Guid estanteriaId, AppDbContext db, CancellationToken ct)
    {
        if (await db.Estanterias.AsNoTracking().SingleOrDefaultAsync(e => e.Id == estanteriaId && e.Activa, ct) is not { } mueble) return Results.NotFound();
        var ids = await db.Ubicaciones.AsNoTracking().Where(u => u.Activa && u.EstanteriaId == estanteriaId).Select(u => u.Id).ToListAsync(ct);
        var contenedores = (await db.Contenedores.AsNoTracking().Where(c => c.NichoId != null && ids.Contains(c.NichoId.Value))
            .Select(c => new { c.Id, Nicho = c.NichoId!.Value }).ToListAsync(ct)).ToLookup(c => c.Nicho, c => c.Id);
        var todas = ids.Concat(contenedores.SelectMany(c => c)).ToList();
        var fichas = await StockEndpoints.Fichas(db, todas, ct);
        var saldos = await Saldos.Calcular(db, todas, ct: ct);
        var idsArticulos = saldos.Select(s => s.ArticuloId).Distinct().ToList();
        var articulos = await db.Articulos.AsNoTracking().Where(a => idsArticulos.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var acceso = Mobiliario.Leer(mueble.ConfiguracionMueble)?.Acceso;
        var claves = await db.Ubicaciones.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => new { u.Nivel, u.Posicion, u.CaraB }, ct);
        return Results.Ok(ids.SelectMany(id => contenedores[id].Any() ? contenedores[id].Select(c => (id, lugar: c)) : [(id, lugar: id)]).Select(x => new
        {
            ubicacion = fichas[x.lugar],
            dentroDe = x.lugar == x.id ? null : fichas[x.id].Codigo,
            claves[x.id].Nivel, claves[x.id].Posicion, claves[x.id].CaraB,
            cara = acceso?.Cara(claves[x.id].Nivel, claves[x.id].Posicion, claves[x.id].CaraB),
            contenido = saldos.Where(s => s.UbicacionId == x.lugar).Where(s => s.Cantidad > 0)
                .OrderBy(s => articulos[s.ArticuloId].Nombre).ThenBy(s => articulos[s.ArticuloId].Talle)
                .Select(s => new { articulo = StockEndpoints.Datos(articulos[s.ArticuloId]), cantidad = s.Cantidad }).ToList(),
        }).OrderBy(x => x.ubicacion.Codigo, StringComparer.Ordinal));
    }
}
