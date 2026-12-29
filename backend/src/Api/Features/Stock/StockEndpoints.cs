using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Api.Features.Deposito;
using Api.Features.Pedidos;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

/// <param name="DesdeId">De dónde sale; null = de afuera (guardar).</param>
/// <param name="HaciaId">A dónde va; null = afuera (retirar).</param>
/// <param name="IdLectura">Uno por lectura, generado por la web. Si llega repetido (un reintento tras un corte), se devuelve el movimiento ya registrado.</param>
/// <param name="FaltaVista">
/// Al guardar «todo lo que falta» en la carga inicial: lo que faltaba ubicar cuando se tocó el botón. Si otra persona ubicó
/// algo en el medio, no se guarda y se devuelve lo que falta ahora.
/// </param>
public sealed record PedidoMovimiento(Guid ArticuloId, decimal Cantidad, Guid? DesdeId, Guid? HaciaId, string? Nota, Guid? IdLectura = null, long? RevisionStock = null, Guid? SectorId = null, decimal? FaltaVista = null);

public sealed record PedidoConfiguracion(Guid? UbicacionFijaId, bool NoSeGuarda);

/// <summary>Marcar o desmarcar «Local» de uno o varios artículos.</summary>
public sealed record PedidoLocal(List<Guid>? Ids, bool EnLocal);
public sealed record PedidoNoSeGuarda(List<Guid>? Ids, bool NoSeGuarda);

/// <summary>Guardar, mover, retirar y consultar mercadería por ubicación. El saldo sale siempre de sumar movimientos.</summary>
public static partial class StockEndpoints
{
    /// <summary>De a un movimiento por vez: el saldo se controla y se escribe sin que nadie se meta en el medio.</summary>
    internal const long CerrojoStock = 0x4D_4F_52_4F_53_54_4B; // "MOROSTK"
    public const decimal CantidadMaxima = 1_000_000;
    public const int MinutosParaDeshacer = 10;
    public const int LargoNota = 200;
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/lectura", Lectura).RequerirPermiso("stock.ver");
        grupo.MapGet("/progreso", Progreso).RequerirPermiso("stock.ver");
        grupo.MapPost("/conteos", Contar).RequerirPermiso("stock.mover");
        grupo.MapPut("/articulos/{id:guid}/clasificacion", Clasificar).RequerirPermiso("stock.configurar");
        grupo.MapGet("/ubicaciones/{id:guid}", Ubicacion).RequerirPermiso("stock.ver");
        grupo.MapGet("/articulos/{id:guid}", Articulo).RequerirPermiso("stock.ver");
        grupo.MapPut("/articulos/{id:guid}/configuracion", Configurar).RequerirPermiso("stock.configurar");
        grupo.MapPut("/articulos/local", MarcarLocal).RequerirPermiso("stock.mover");
        grupo.MapPut("/articulos/no-se-guarda", MarcarNoSeGuarda).RequerirPermiso("stock.configurar");
        AbcEndpoints.Mapear(grupo);
        MapearCiclicos(grupo);
        CargaInicial.Mapear(grupo);
        LocalStock.Mapear(grupo);
        NuncaExhibidos.Mapear(grupo);
        MapearContarTodo(grupo);
        grupo.MapGet("/movimientos", Historial).RequerirPermiso("stock.ver");
        grupo.MapGet("/recepciones", Recepciones).RequerirPermiso("stock.mover");
        grupo.MapGet("/recepciones/{id:guid}", VerRecepcion).RequerirPermiso("stock.mover");
        grupo.MapPost("/recepciones", CrearRecepcion).RequerirPermiso("stock.mover");
        grupo.MapPost("/recepciones/{id:guid}", OperarRecepcion).RequerirPermiso("stock.mover");
        grupo.MapPost("/movimientos", Mover).RequerirPermiso("stock.mover");
        grupo.MapPost("/movimientos/{id:long}/deshacer", Deshacer).RequerirPermiso("stock.mover");
    }

    // ——— Lo que devuelve ———

    /// <param name="Tipo">rack, modular, cajones, zona, piso (piso o pallet) o sector.</param>
    /// <param name="SectorId">Si es la ubicación de un sector.</param>
    internal sealed record FichaUbicacion(Guid Id, string Codigo, string Tipo, string Descripcion, bool Activa, Guid? EstanteriaId, Guid? ZonaId, Guid? SectorId = null, Guid? PlantaId = null);

    internal static async Task<Dictionary<Guid, FichaUbicacion>> Fichas(AppDbContext db, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var lista = ids.Distinct().ToList();
        var filas = await (from u in db.Ubicaciones.AsNoTracking().Where(u => lista.Contains(u.Id))
                           join e in db.Estanterias.AsNoTracking() on u.EstanteriaId equals e.Id into es
                           from e in es.DefaultIfEmpty()
                           join z in db.Zonas.AsNoTracking() on u.ZonaId equals z.Id into zs
                           from z in zs.DefaultIfEmpty()
                           select new { u, mueble = e == null ? null : e.ConfiguracionMueble, zona = z == null ? null : z.Nombre, tipoZona = z == null ? (TipoZona?)null : z.Tipo, sector = z == null ? null : z.SectorId }).ToListAsync(ct);
        var moviles = await (from c in db.Contenedores.AsNoTracking().Where(c => lista.Contains(c.Id))
                             join padre in db.Ubicaciones on c.NichoId equals padre.Id into padres
                             from padre in padres.DefaultIfEmpty()
                             select new { c.Id, c.Tipo, Padre = padre }).ToDictionaryAsync(c => c.Id, ct);
        var modulares = filas.Where(f => Mobiliario.Leer(f.mueble)?.Tipo == TipoMueble.Modular)
            .Select(f => f.u.EstanteriaId).Distinct().ToList();
        var nichos = new Dictionary<(Guid?, int?, int?), Nicho>();
        if (modulares.Count > 0)
        {
            var interiores = await db.Estanterias.AsNoTracking().Where(e => modulares.Contains(e.Id))
                .Select(e => new { e.Id, e.DistribucionInterna }).ToListAsync(ct);
            foreach (var e in interiores)
                foreach (var n in DistribucionRack.Leer(e.DistribucionInterna)?.Nichos ?? [])
                    nichos[(e.Id, n.Nivel, n.Posicion)] = n;
        }
        return filas.ToDictionary(f => f.u.Id, f =>
        {
            var u = f.u;
            if (moviles.TryGetValue(u.Id, out var movil))
            {
                var detalle = movil.Padre == null ? "retirado del plano" : $"en {movil.Padre.Codigo}";
                return new FichaUbicacion(u.Id, u.Codigo, "contenedor", $"{(movil.Tipo == "Cajon" ? "Cajón" : "Contenedor")} {detalle}",
                    u.Activa, movil.Padre?.EstanteriaId, null, PlantaId: u.PlantaId);
            }
            if (u.ZonaId is not null)
                return f.tipoZona switch
                {
                    TipoZona.Sector => new FichaUbicacion(u.Id, u.Codigo, "sector", $"Sector {f.zona}, sin estante exacto", u.Activa, null, u.ZonaId, f.sector, PlantaId: u.PlantaId),
                    TipoZona.Piso => new FichaUbicacion(u.Id, u.Codigo, "piso", $"Piso o pallet {f.zona}", u.Activa, null, u.ZonaId, PlantaId: u.PlantaId),
                    _ => new FichaUbicacion(u.Id, u.Codigo, "zona", $"Zona {f.zona}", u.Activa, null, u.ZonaId, PlantaId: u.PlantaId),
                };
            var mueble = Mobiliario.Leer(f.mueble);
            var tipo = mueble?.Tipo ?? TipoMueble.Rack;
            var nombre = tipo switch { TipoMueble.Modular => "Mueble modular", TipoMueble.Cajones => "Mueble para cajones", _ => "Rack" };
            var lugar = tipo == TipoMueble.Rack ? $"nivel {u.Nivel}" : $"fila {u.Nivel}";
            if (u.Posicion >= 100) lugar += $", tramo {u.Posicion / 100 + 1}";
            if (u.Posicion is > 1 || u.Codigo.Contains("-C")) lugar += tipo == TipoMueble.Cajones ? $", cajón {u.Posicion}" : $", posición {u.Posicion % 100}";
            if (nichos.TryGetValue((u.EstanteriaId, u.Nivel, u.Posicion), out var nicho))
                lugar = $"nicho a {nicho.X:0.##} cm de la izquierda y {nicho.Z:0.##} cm de la base";
            if (mueble?.Acceso is { } acceso)
                lugar += acceso.Cara(u.Nivel, u.Posicion, u.CaraB) switch
                {
                    "AB" => $", caras A y B (B por pasillo {acceso.PasilloB})",
                    "B" => $", cara B, pasillo {acceso.PasilloB}",
                    _ => ", cara A"
                };
            return new FichaUbicacion(u.Id, u.Codigo, tipo.ToString().ToLowerInvariant(), $"{nombre}, {lugar}", u.Activa, u.EstanteriaId, null, PlantaId: u.PlantaId);
        });
    }

    internal static object Datos(Articulo a, string? codigoFija = null) => new
    {
        a.Id,
        a.Codigo,
        a.Nombre,
        a.Talle,
        a.Color,
        a.CodigosBarra,
        a.MarcaLocal,
        a.CategoriaLocal,
        stockDux = a.Stock,
        a.Activo,
        a.NoSeGuarda,
        a.EnLocal,
        ubicacionFija = a.UbicacionFijaId is { } f ? new { id = f, codigo = codigoFija } : null,
    };

    internal static IResult Conflicto(string motivo, string titulo, object? detalle = null)
    {
        var extensiones = new Dictionary<string, object?> { ["motivo"] = motivo };
        if (detalle is not null) extensiones["detalle"] = detalle;
        return Results.Problem(statusCode: 409, title: titulo, extensions: extensiones);
    }

    private static IResult Invalido(string campo, string mensaje) => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    // ——— Consultas ———

    /// <summary>
    /// Lo que se escaneó o escribió: una ubicación, uno o varios artículos (un mismo código con talles o colores), o por qué
    /// no sirve. Sin distinguir mayúsculas en las ubicaciones; los códigos de Dux, tal cual.
    /// </summary>
    private static async Task<List<Articulo>> PorCodigo(AppDbContext db, string texto, CancellationToken ct)
    {
        var porBarras = await db.Articulos.AsNoTracking().Where(a => a.Activo && a.CodigosBarra.Contains(texto)).ToListAsync(ct);
        return porBarras.Count > 0 ? porBarras
            : await db.Articulos.AsNoTracking().Where(a => a.Activo && a.Codigo == texto).OrderBy(a => a.Talle).ThenBy(a => a.Color).ToListAsync(ct);
    }

    private static async Task<IResult> Lectura(string? codigo, AppDbContext db, CancellationToken ct)
    {
        var texto = codigo?.Trim() ?? "";
        if (texto.Length is 0 or > 100) return Invalido("codigo", "Escaneá o escribí un código.");

        var ubicacion = await db.Ubicaciones.AsNoTracking().Where(u => u.Activa && u.Codigo == texto).Select(u => u.Id).FirstOrDefaultAsync(ct);
        if (ubicacion != Guid.Empty) return Results.Ok(new { tipo = "ubicacion", ubicacion = (await Fichas(db, [ubicacion], ct))[ubicacion] });

        var articulos = await PorCodigo(db, texto, ct);
        if (articulos.Count > 0)
        {
            var fijas = await CodigosDe(db, articulos.Select(a => a.UbicacionFijaId), ct);
            return Results.Ok(new { tipo = "articulo", articulos = articulos.Select(a => Datos(a, a.UbicacionFijaId is { } f ? fijas.GetValueOrDefault(f) : null)) });
        }

        var estanterias = await db.Estanterias.AsNoTracking().Where(e => e.Activa).Select(e => new { e.Pasillo, e.Numero, e.ConfiguracionMueble }).ToListAsync(ct);
        var mueble = estanterias.FirstOrDefault(e => string.Equals(CodigosUbicacion.DeEstanteria(e.Pasillo, e.Numero), texto, StringComparison.OrdinalIgnoreCase));
        if (mueble is not null)
            return Mobiliario.Leer(mueble.ConfiguracionMueble)?.Almacena == false
                ? Results.Ok(new { tipo = "mesa", mensaje = $"{texto.ToUpperInvariant()} es una mesa: no tiene ubicaciones y no se guarda nada en ella." })
                : Results.Ok(new { tipo = "mueble", mensaje = $"{texto.ToUpperInvariant()} es un mueble entero: escaneá la etiqueta de un nivel o un nicho." });
        if (await db.Ubicaciones.AnyAsync(u => !u.Activa && u.Codigo == texto, ct))
            return Results.Ok(new { tipo = "inactiva", mensaje = $"La ubicación {texto.ToUpperInvariant()} ya no existe en el plano." });
        return Results.Ok(new { tipo = "nada", mensaje = $"No hay ninguna ubicación ni producto «{texto}»." });
    }

    private static async Task<Dictionary<Guid, string>> CodigosDe(AppDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var lista = ids.OfType<Guid>().Distinct().ToList();
        return lista.Count == 0 ? [] : await db.Ubicaciones.AsNoTracking().Where(u => lista.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Codigo, ct);
    }

    /// <summary>Qué hay en una ubicación.</summary>
    private static async Task<IResult> Ubicacion(Guid id, AppDbContext db, CancellationToken ct)
    {
        if ((await Fichas(db, [id], ct)).GetValueOrDefault(id) is not { } ficha) return Results.NotFound();
        var saldos = await Saldos.Calcular(db, [id], ct: ct);
        var ids = saldos.Select(s => s.ArticuloId).ToList();
        var articulos = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        return Results.Ok(new
        {
            ubicacion = ficha,
            contenido = saldos.OrderBy(s => articulos[s.ArticuloId].Codigo, StringComparer.Ordinal).ThenBy(s => articulos[s.ArticuloId].Talle).ThenBy(s => articulos[s.ArticuloId].Color)
                .Select(s => new { articulo = Datos(articulos[s.ArticuloId]), cantidad = s.Cantidad }).ToList(),
        });
    }

    /// <summary>Dónde está un artículo y cuánto hay en cada lugar. La ubicación fija va primera, aunque esté vacía.</summary>
    private static async Task<IResult> Articulo(Guid id, AppDbContext db, CancellationToken ct)
    {
        if (await db.Articulos.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct) is not { } articulo) return Results.NotFound();
        var revision = await Revision(db,id,ct);
        var conteos = await Vigentes(db,id,ct);
        var saldos = await Saldos.Calcular(db, articulo: id, ct: ct);
        var ids = saldos.Select(s => (Guid?)s.UbicacionId).Append(articulo.UbicacionFijaId).OfType<Guid>().Concat(conteos.Keys);
        var fichas = await Fichas(db, ids, ct);
        var cantidades = saldos.ToDictionary(s => s.UbicacionId, s => s.Cantidad);
        var lugares = fichas.Values
            .Where(f => f.Activa || cantidades.ContainsKey(f.Id))
            .Select(f => new { ubicacion = f, cantidad = cantidades.GetValueOrDefault(f.Id), fija = f.Id == articulo.UbicacionFijaId, conteo = conteos.GetValueOrDefault(f.Id) })
            .OrderByDescending(x => x.fija).ThenBy(x => x.ubicacion.Codigo, StringComparer.Ordinal).ToList();
        var existencia = await Existencias.De(db, articulo, ct);
        return Results.Ok(new
        {
            articulo = Datos(articulo, articulo.UbicacionFijaId is { } f ? fichas.GetValueOrDefault(f)?.Codigo : null),
            ubicaciones = lugares,
            revisionStock = revision,
            verificado = lugares.Sum(l => l.conteo?.Cantidad ?? 0),
            sinVerificar = lugares.Where(l=>l.conteo == null).Sum(l=>l.cantidad),
            pendiente = articulo.Stock is decimal dux ? Math.Max(0, dux - saldos.Sum(s=>s.Cantidad)) : (decimal?)null,
            diferencia = saldos.Sum(s=>s.Cantidad) - articulo.Stock,
            ubicado = saldos.Sum(s => s.Cantidad),
            // «pendiente» es lo de José (Dux − ubicado); lo pagado sin retirar va con otro nombre para no pisarlo.
            pagadoSinRetirar = existencia.Pendiente, existencia.Falta, existencia.Sobrante, local = existencia.DatosLocal(),
        });
    }

    /// <summary>Los últimos movimientos de una ubicación, de un artículo o propios.</summary>
    private static async Task<IResult> Historial(Guid? ubicacionId, Guid? articuloId, bool? mios, int? limite, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var yo = persona.IdUsuario();
        var consulta = db.Movimientos.AsNoTracking();
        if (ubicacionId is { } u) consulta = consulta.Where(m => m.DesdeId == u || m.HaciaId == u);
        if (articuloId is { } a) consulta = consulta.Where(m => m.ArticuloId == a);
        if (mios == true) consulta = consulta.Where(m => m.UsuarioId == yo);
        var lista = await consulta.OrderByDescending(m => m.Id).Take(Math.Clamp(limite ?? 30, 1, 200)).ToListAsync(ct);
        var idsMov = lista.Select(m => m.Id).ToList();
        var deshechos = (await db.Movimientos.AsNoTracking().Where(m => m.DeshaceId != null && idsMov.Contains(m.DeshaceId.Value)).Select(m => m.DeshaceId!.Value).ToListAsync(ct)).ToHashSet();
        var idsArt = lista.Select(m => m.ArticuloId).Distinct().ToList();
        var articulos = await db.Articulos.AsNoTracking().Where(x => idsArt.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var codigos = await CodigosDe(db, lista.SelectMany(m => new[] { m.DesdeId, m.HaciaId }), ct);
        var limiteDeshacer = DateTimeOffset.UtcNow.AddMinutes(-MinutosParaDeshacer);
        return Results.Ok(lista.Select(m => new
        {
            m.Id,
            m.FechaHora,
            m.Usuario,
            m.Motivo,
            m.Cantidad,
            m.Nota,
            m.DeshaceId,
            m.OtroArticuloEnLaGaveta,
            articulo = Datos(articulos[m.ArticuloId]),
            desde = m.DesdeId is { } d ? new { id = d, codigo = codigos.GetValueOrDefault(d) } : null,
            hacia = m.HaciaId is { } h ? new { id = h, codigo = codigos.GetValueOrDefault(h) } : null,
            deshecho = deshechos.Contains(m.Id),
            puedeDeshacer = m.UsuarioId == yo && m.Motivo != MotivoMovimiento.Deshacer && m.Motivo != MotivoMovimiento.Ajuste && !deshechos.Contains(m.Id) && m.FechaHora > limiteDeshacer,
        }));
    }

    // ——— Movimientos ———

    /// <summary>Los dos cerrojos: el del plano compartido (nadie da de baja una ubicación en el medio) y el del stock, exclusivo.</summary>
    internal static async Task Cerrar(AppDbContext db, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock_shared({PlanoEndpoints.CerrojoPlano})", ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({CerrojoStock})", ct);
    }

    private static string? ErrorCantidad(decimal cantidad) =>
        cantidad <= 0 || cantidad > CantidadMaxima ? $"La cantidad va de más de 0 hasta {CantidadMaxima:N0}."
        : decimal.Round(cantidad, 3) != cantidad ? "La cantidad admite hasta tres decimales." : null;

    private static async Task<IResult> Mover(PedidoMovimiento p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (ErrorCantidad(p.Cantidad) is { } error) return Invalido("cantidad", error);
        if (p.DesdeId is null && p.HaciaId is null) return Invalido("ubicacion", "Falta de dónde sale o a dónde va.");
        if (p.DesdeId == p.HaciaId) return Invalido("ubicacion", "Sale y llega a la misma ubicación.");
        if (p.Nota?.Trim() is { Length: > LargoNota }) return Invalido("nota", $"La nota va hasta {LargoNota} caracteres.");

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        // Con el cerrojo tomado: dos reintentos simultáneos de la misma lectura no pasan los dos.
        if (p.IdLectura is { } lectura && await db.Movimientos.AsNoTracking().SingleOrDefaultAsync(m => m.IdLectura == lectura, ct) is { } anterior)
        {
            if (anterior.ArticuloId != p.ArticuloId || anterior.Cantidad != p.Cantidad || anterior.DesdeId != p.DesdeId || anterior.HaciaId != p.HaciaId)
                return Conflicto("lecturaRepetida", "Esa lectura ya se registró con otro producto, cantidad o ubicación.");
            return Results.Ok(await Respuesta(db, anterior, repetido: true, ct));
        }
        if (await db.Articulos.SingleOrDefaultAsync(a => a.Id == p.ArticuloId, ct) is not { } articulo) return Results.NotFound();
        if (p.RevisionStock is long revision && revision != await Revision(db, p.ArticuloId, ct))
            return StockCambio();
        if (p.SectorId is Guid sector && p.HaciaId is Guid destino && !await EnSector(db,destino,sector,ct))
            return Conflicto("sector","La ubicación no pertenece al sector elegido.");
        var motivo = p.DesdeId is null ? MotivoMovimiento.Guardar : p.HaciaId is null ? MotivoMovimiento.Retirar : MotivoMovimiento.Mover;
        if (articulo.NoSeGuarda && motivo != MotivoMovimiento.Retirar)
            return Conflicto("noSeGuarda", $"{articulo.Visible()} está marcado como «no se guarda en el depósito».");
        if (!articulo.Activo && motivo == MotivoMovimiento.Guardar)
            return Conflicto("inactivo", $"{articulo.Visible()} ya no está habilitado en Dux: no se puede guardar.");

        // Lo que falta pudo cambiar desde que se vio la lista: otra persona guardó, hubo una venta o un pedido, o se sincronizó Dux.
        // No se sabe cuál fue, así que el aviso no culpa a nadie. Con el cerrojo tomado, se compara y se avisa.
        if (p.FaltaVista is { } vista && motivo == MotivoMovimiento.Guardar && (await Existencias.De(db, articulo, ct)).Falta is var falta && falta != vista)
            return Conflicto("faltaCambio",
                $"Cambió lo que falta ubicar de {articulo.Codigo}: ahora son {falta:0.###}, no {vista:0.###}. No se guardó nada.", new { falta });

        var resultado = await Registrar(db, persona, articulo, p.Cantidad, p.DesdeId, p.HaciaId, motivo, p.Nota?.Trim() is { Length: > 0 } n ? n : null, null,
            p.IdLectura, ct);
        if (resultado.Error is not null) return resultado.Error;
        await transaccion.CommitAsync(ct);
        return Results.Ok(resultado.Respuesta);
    }

    private static async Task<IResult> Deshacer(long id, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        if (await db.Movimientos.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, ct) is not { } original) return Results.NotFound();
        if (original.RecepcionId != null) return Conflicto("recepcion", "El movimiento pertenece a una recepción.");
        if (original.UsuarioId != persona.IdUsuario()) return Conflicto("ajeno", "Sólo se deshace un movimiento propio.");
        if (original.Motivo == MotivoMovimiento.Deshacer) return Conflicto("deshacer", "Un «deshacer» no se deshace: hacé el movimiento de nuevo.");
        if (original.Motivo == MotivoMovimiento.Ajuste) return Conflicto("deshacer", "Un ajuste de «Contar todo» no se deshace: contá de nuevo.");
        if (original.FechaHora < DateTimeOffset.UtcNow.AddMinutes(-MinutosParaDeshacer))
            return Conflicto("tarde", $"Pasaron más de {MinutosParaDeshacer} minutos: corregilo con otro movimiento.");
        if (await db.Movimientos.AnyAsync(m => m.DeshaceId == id, ct)) return Conflicto("deshecho", "Ese movimiento ya se deshizo.");
        var articulo = await db.Articulos.SingleAsync(a => a.Id == original.ArticuloId, ct);

        var resultado = await Registrar(db, persona, articulo, original.Cantidad, original.HaciaId, original.DesdeId, MotivoMovimiento.Deshacer, null, id, null, ct,
            original.LineaPedidoId);
        if (resultado.Error is not null) return resultado.Error;
        // Deshacer «Pasar al local» deshace las dos cosas: el retiro y, si la puso ese pase, la marca.
        var quitada = original.IdLectura is { } lectura && original.Nota == LocalStock.Pasado
            ? await LocalStock.DeshacerPase(db, persona, articulo, lectura, ct) : null;
        await transaccion.CommitAsync(ct);
        if (quitada is null) return Results.Ok(resultado.Respuesta);
        var respuesta = JsonSerializer.SerializeToNode(resultado.Respuesta, JsonSerializerOptions.Web)!.AsObject();
        respuesta["paseAlLocal"] = new System.Text.Json.Nodes.JsonObject { ["quitada"] = quitada.Value };
        return Results.Ok(respuesta);
    }

    internal sealed record Resultado(IResult? Error, object? Respuesta);

    /// <summary>
    /// Controla las ubicaciones y el saldo, y escribe. Se llama con los cerrojos tomados. En un mismo lugar se guardan
    /// productos distintos, sin aviso: la regla de un artículo por gaveta se sacó en la carga inicial.
    /// </summary>
    internal static async Task<Resultado> Registrar(AppDbContext db, ClaimsPrincipal persona, Articulo articulo, decimal cantidad, Guid? desde, Guid? hacia,
        MotivoMovimiento motivo, string? nota, long? deshace, Guid? idLectura, CancellationToken ct, Guid? lineaPedido = null, Guid? recepcionId = null)
    {
        var fichas = await Fichas(db, new[] { desde, hacia }.OfType<Guid>(), ct);
        foreach (var id in new[] { desde, hacia }.OfType<Guid>())
        {
            if (fichas.GetValueOrDefault(id) is not { } f) return new(Results.NotFound(), null);
            if (!f.Activa) return new(Conflicto("inactiva", $"La ubicación {f.Codigo} ya no existe en el plano."), null);
        }
        if (hacia is Guid destino && await db.Contenedores.AnyAsync(c => c.NichoId == destino, ct))
            return new(Conflicto("contenedores", "El nicho tiene contenedores. Escaneá el código del contenedor de destino."), null);
        decimal? saldoDesde = null;
        if (desde is { } d)
        {
            saldoDesde = await Saldos.De(db, d, articulo.Id, ct);
            if (fichas[d].ZonaId != null && recepcionId == null && saldoDesde >= cantidad && saldoDesde - cantidad < await EnRecepcion(db, d, articulo.Id, ct))
                return new(Conflicto("recepcion", "Hay unidades pendientes de almacenamiento. Completá el traslado desde Recepciones."), null);
            if (saldoDesde < cantidad)
                return new(Conflicto("saldo", $"En {fichas[d].Codigo} hay {saldoDesde:0.###} de {articulo.Visible()}: no alcanza para sacar {cantidad:0.###}.",
                    new { disponible = saldoDesde }), null);
        }
        var movimiento = new Movimiento
        {
            FechaHora = DateTimeOffset.UtcNow, UsuarioId = persona.IdUsuario(), Usuario = persona.FindFirstValue("usuario") ?? "",
            ArticuloId = articulo.Id, Cantidad = cantidad, DesdeId = desde, HaciaId = hacia, Motivo = motivo, Nota = nota, DeshaceId = deshace,
            IdLectura = idLectura, LineaPedidoId = lineaPedido, RecepcionId = recepcionId,
        };
        db.Movimientos.Add(movimiento);
        if (desde is Guid origen && hacia is Guid destinoPiso && fichas[origen].PlantaId != fichas[destinoPiso].PlantaId)
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                Entidad = "Movimiento", EntidadId = movimiento.Id.ToString(), Accion = "Traslado",
                FechaHora = movimiento.FechaHora, Usuario = movimiento.Usuario, UsuarioId = movimiento.UsuarioId,
                Descripcion = $"Entre plantas: {fichas[origen].Codigo} → {fichas[destinoPiso].Codigo}",
                DetalleJson = System.Text.Json.JsonSerializer.Serialize(new { desde, hacia, origen = fichas[origen].PlantaId, destinoPiso = fichas[destinoPiso].PlantaId })
            });
        await db.SaveChangesAsync(ct);
        return new(null, await Respuesta(db, movimiento, repetido: false, ct));
    }

    /// <summary>El movimiento y cómo quedaron sus ubicaciones. Igual para uno nuevo y para una lectura repetida.</summary>
    private static async Task<object> Respuesta(AppDbContext db, Movimiento m, bool repetido, CancellationToken ct)
    {
        var fichas = await Fichas(db, new[] { m.DesdeId, m.HaciaId }.OfType<Guid>(), ct);
        // Al guardar, cuánto falta ubicar según Dux. Si se guardó de más, la web avisa sin frenar: Dux también puede estar mal.
        var existencia = m.Motivo == MotivoMovimiento.Guardar ? await Existencias.De(db, await db.Articulos.AsNoTracking().SingleAsync(a => a.Id == m.ArticuloId, ct), ct) : null;
        return new
        {
            m.Id,
            m.Motivo,
            m.Cantidad,
            m.FechaHora,
            m.OtroArticuloEnLaGaveta,
            m.IdLectura,
            repetido,
            desde = m.DesdeId is { } x ? new { ubicacion = fichas[x], saldo = await Saldos.De(db, x, m.ArticuloId, ct) } : null,
            hacia = m.HaciaId is { } y ? new { ubicacion = fichas[y], saldo = await Saldos.De(db, y, m.ArticuloId, ct) } : null,
            existencia = existencia is null ? null : new { dux = existencia.Dux, existencia.Falta, existencia.Sobrante, existencia.EnLocal, local = existencia.Local },
        };
    }

    // ——— Local ———

    public const int MaximoLocalPorVez = 500;

    /// <summary>
    /// Marca o desmarca «Local»: está físicamente en el local. Alcanza con poder mover mercadería. Lo que no se guarda en el
    /// depósito no se puede marcar (no son productos del local). Queda en la auditoría, uno por artículo.
    /// </summary>
    private static async Task<IResult> MarcarLocal(PedidoLocal p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var ids = (p.Ids ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaximoLocalPorVez) return Invalido("ids", $"Elegí de 1 a {MaximoLocalPorVez} productos.");
        var articulos = await db.Articulos.Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        if (articulos.Count != ids.Count) return Results.NotFound();
        var omitidos = p.EnLocal ? articulos.Where(a => a.NoSeGuarda).ToList() : [];
        var ahora = DateTimeOffset.UtcNow;
        var cambiados = 0;
        foreach (var a in articulos.Except(omitidos).Where(a => a.EnLocal != p.EnLocal))
        {
            var (primeraAntes, ultimaAntes) = (a.PrimeraVezLocal, a.UltimaVezLocal);
            if (p.EnLocal) LocalStock.Poner(a, ahora);
            else (a.EnLocal, a.EnLocalDesde) = (false, null);
            cambiados++;
            // El artículo no es una Entidad (lo escribe la sincronización): el cambio se registra a mano.
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = ahora,
                UsuarioId = persona.IdUsuario(),
                Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = "Cambio",
                Entidad = "Articulo",
                EntidadId = a.Id.ToString(),
                Descripcion = a.Visible(),
                DetalleJson = JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["EnLocal"] = new { antes = !p.EnLocal, ahora = p.EnLocal }, ["primeraAntes"] = primeraAntes, ["ultimaAntes"] = ultimaAntes,
                }, Json),
            });
        }
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            cambiados,
            omitidos = omitidos.Select(a => new { a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, motivo = "Está marcado «no se guarda en el depósito»." }),
        });
    }

    /// <summary>
    /// Marca o desmarca «no se guarda en el depósito» de a varios (envíos, servicios, fletes). Sólo con «stock.configurar»; lo
    /// decide una persona, nunca se marca solo. Con el cerrojo de stock tomado, para que nadie guarde mientras tanto. No se marcan
    /// los que tienen algo ubicado, los «Local» ni los que tienen ubicación fija: se devuelven con el motivo. Queda en la
    /// auditoría, uno por artículo.
    /// </summary>
    private static async Task<IResult> MarcarNoSeGuarda(PedidoNoSeGuarda p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var ids = (p.Ids ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaximoLocalPorVez) return Invalido("ids", $"Elegí de 1 a {MaximoLocalPorVez} productos.");
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        var articulos = await db.Articulos.Where(a => ids.Contains(a.Id)).ToListAsync(ct);
        if (articulos.Count != ids.Count) return Results.NotFound();
        var ubicado = p.NoSeGuarda
            ? (await Saldos.Calcular(db, ct: ct, articulos: [.. ids])).GroupBy(s => s.ArticuloId).ToDictionary(g => g.Key, g => g.Sum(s => s.Cantidad))
            : [];
        string? Motivo(Articulo a) =>
            !p.NoSeGuarda ? null
            : a.EnLocal ? "Está marcado «Local»: es un producto del local."
            : ubicado.GetValueOrDefault(a.Id) is > 0 and var n ? $"Tiene {n:0.###} ubicado en el depósito: retiralo antes."
            : a.UbicacionFijaId is not null ? "Tiene ubicación fija: sacásela antes."
            : null;
        var omitidos = articulos.Where(a => a.NoSeGuarda != p.NoSeGuarda).Select(a => (a, motivo: Motivo(a))).Where(x => x.motivo is not null).ToList();
        var ahora = DateTimeOffset.UtcNow;
        var cambiados = 0;
        foreach (var a in articulos.Where(a => a.NoSeGuarda != p.NoSeGuarda).Except(omitidos.Select(x => x.a)))
        {
            a.NoSeGuarda = p.NoSeGuarda;
            cambiados++;
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = ahora,
                UsuarioId = persona.IdUsuario(),
                Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = "Cambio",
                Entidad = "Articulo",
                EntidadId = a.Id.ToString(),
                Descripcion = a.Visible(),
                DetalleJson = JsonSerializer.Serialize(new Dictionary<string, object?> { ["NoSeGuarda"] = new { antes = !p.NoSeGuarda, ahora = p.NoSeGuarda } }, Json),
            });
        }
        await db.SaveChangesAsync(ct);
        if (p.NoSeGuarda && cambiados > 0)
        {
            var marcados = articulos.Where(a => a.NoSeGuarda).Select(a => a.Id).ToList();
            await Preparacion.Destrabar(db, await Preparacion.AbiertosCon(db, marcados, ct), persona.IdUsuario(), persona.FindFirstValue("usuario") ?? "", "No se guarda en el depósito", ct);
            await db.SaveChangesAsync(ct);
        }
        await transaccion.CommitAsync(ct);
        return Results.Ok(new
        {
            cambiados,
            omitidos = omitidos.Select(x => new { x.a.Id, x.a.Codigo, x.a.Nombre, x.a.Talle, x.a.Color, x.motivo }),
        });
    }

    // ——— Configuración del artículo ———

    private static async Task<IResult> Configurar(Guid id, PedidoConfiguracion p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        if (await db.Articulos.SingleOrDefaultAsync(a => a.Id == id, ct) is not { } articulo) return Results.NotFound();
        string? codigoFija = null;
        if (p.UbicacionFijaId is { } fija)
        {
            if ((await Fichas(db, [fija], ct)).GetValueOrDefault(fija) is not { Activa: true } f) return Invalido("ubicacionFijaId", "Esa ubicación no existe en el plano.");
            if (p.NoSeGuarda) return Invalido("ubicacionFijaId", "Un artículo que no se guarda no tiene ubicación fija.");
            codigoFija = f.Codigo;
        }
        if (p.NoSeGuarda && articulo.EnLocal)
            return Conflicto("enLocal", $"{articulo.Visible()} está marcado «Local»: un producto del local no puede ser también «no se guarda». Sacale la marca primero.");
        if (p.NoSeGuarda && !articulo.NoSeGuarda && (await Saldos.Calcular(db, articulo: id, ct: ct)).Any(s => s.Cantidad > 0))
            return Conflicto("conStock", $"{articulo.Visible()} está guardado en el depósito: retiralo antes de marcarlo como «no se guarda».");

        var cambios = new Dictionary<string, object?>();
        if (articulo.UbicacionFijaId != p.UbicacionFijaId)
        {
            var anterior = (await CodigosDe(db, [articulo.UbicacionFijaId], ct)).Values.FirstOrDefault();
            cambios["UbicacionFija"] = new { antes = anterior, ahora = codigoFija };
        }
        if (articulo.NoSeGuarda != p.NoSeGuarda) cambios["NoSeGuarda"] = new { antes = articulo.NoSeGuarda, ahora = p.NoSeGuarda };
        (articulo.UbicacionFijaId, articulo.NoSeGuarda) = (p.UbicacionFijaId, p.NoSeGuarda);
        // El artículo no es una Entidad (lo escribe la sincronización): este cambio se registra a mano.
        if (cambios.Count > 0)
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = DateTimeOffset.UtcNow,
                UsuarioId = persona.IdUsuario(),
                Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = "Cambio",
                Entidad = "Articulo",
                EntidadId = articulo.Id.ToString(),
                Descripcion = articulo.Visible(),
                DetalleJson = JsonSerializer.Serialize(cambios, Json),
            });
        await db.SaveChangesAsync(ct);
        // Un envío o un servicio que traba pedidos a medio armar: con esto ya no queda nada por sacar.
        if (cambios.ContainsKey("NoSeGuarda") && p.NoSeGuarda)
        {
            await Preparacion.Destrabar(db, await Preparacion.AbiertosCon(db, [id], ct), persona.IdUsuario(), persona.FindFirstValue("usuario") ?? "", "No se guarda en el depósito", ct);
            await db.SaveChangesAsync(ct);
        }
        await transaccion.CommitAsync(ct);
        return Results.Ok(Datos(articulo, codigoFija));
    }
}
