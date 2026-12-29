using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Deposito;

/// <param name="Contorno">La forma real, en orden. Null: el rectángulo de ancho por largo. Con contorno, ancho y largo salen de sus puntos.</param>
public sealed record DatosPlano(string? Nombre, double Ancho, double Largo, double Alto, double CroquisEscala, double CroquisX, double CroquisY, double CroquisOpacidad,
    List<Punto>? Contorno = null, List<List<Punto>>? Exclusiones = null);
/// <param name="Codigo">El de su ubicación (para guardar «en el sector»). Sin código se conserva el que tenía o se genera uno.</param>
public sealed record DatosSector(Guid Id, string? Nombre, string? Color, double X, double Y, double Ancho, double Largo, double Rotacion, string? Codigo = null);
public sealed record DatosEstanteria(Guid Id, int Pasillo, int Numero, double X, double Y, double Rotacion, double Ancho, double Profundidad, double Alto,
    int Niveles, int PosicionesPorNivel, Guid? SectorId, double? AnchoUtilCm = null, double? AlturaUtilCm = null,
    DistribucionRack? Distribucion = null, Mobiliario? Mueble = null);
public sealed record DatosZona(Guid Id, TipoZona Tipo, string? Nombre, string? Codigo, double X, double Y, double Ancho, double Largo, double Rotacion);

/// <param name="Version">La que se leyó. Si alguien guardó después, 409 y no se cambia nada.</param>
/// <param name="ConfirmarReimpresion">Ya se avisó qué etiquetas pegadas cambian o quedan sin uso, y se acepta.</param>
/// <param name="Estanterias">Las que quedan. Las que no vienen se quitan (quedan inactivas, igual que sus ubicaciones).</param>
public sealed record PedidoPlano(int Version, bool ConfirmarReimpresion, DatosPlano? Plano, List<DatosSector>? Sectores,
    List<DatosEstanteria>? Estanterias, List<DatosZona>? Zonas, List<DatosContenedor>? Contenedores = null);

/// <summary>Una etiqueta pegada que deja de servir: cambia su código (<c>Nuevo</c>) o la ubicación deja de existir (null).</summary>
public sealed record EtiquetaAfectada(string Anterior, string? Nuevo);

/// <summary>Mercadería en una ubicación que el guardado cambia: de código (<c>Nuevo</c>) o la deja inactiva (null).</summary>
public sealed record StockAfectado(string Codigo, string? Nuevo, string Articulo, string Nombre, string? Talle, string? Color, decimal Cantidad)
{
    internal static async Task<List<StockAfectado>> Armar(AppDbContext db, List<(Ubicacion Ubicacion, string Codigo, bool Activa)> tocadas,
        List<Saldo> saldos, CancellationToken ct)
    {
        if (saldos.Count == 0) return [];
        var ids = saldos.Select(s => s.ArticuloId).Distinct().ToList();
        var articulos = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var porId = tocadas.ToDictionary(t => t.Ubicacion.Id);
        return saldos.Select(s =>
        {
            var (u, codigo, activa) = porId[s.UbicacionId];
            var a = articulos[s.ArticuloId];
            return new StockAfectado(u.Codigo, activa ? codigo : null, a.Codigo, a.Nombre, a.Talle, a.Color, s.Cantidad);
        }).Where(s => s.Nuevo != s.Codigo).OrderBy(s => s.Codigo, StringComparer.Ordinal).ThenBy(s => s.Articulo, StringComparer.Ordinal).ToList();
    }
}

/// <summary>
/// El plano se lee y se guarda entero, como lo arma el editor: así se deshace y rehace en el navegador y se guarda de una
/// vez. Al guardar se generan las ubicaciones.
/// </summary>
public static class PlanoEndpoints
{
    /// <summary>Lo toman el guardado del plano y los cambios del croquis: la versión se compara y se sube de a uno.</summary>
    internal const long CerrojoPlano = 0x4D_4F_52_4F_50_4C_4E; // "MOROPLN"
    public const double MedidaMaxima = 500;
    public const double AltoMaximo = 30;
    public const double CoordenadaMaxima = 1000;
    public const int MaximoEstanterias = 2000;
    public const int MaximoUbicaciones = 20_000;

    public static void Mapear(RouteGroupBuilder grupo)
    {
        PlantasEndpoints.Mapear(grupo);
        grupo.MapGet("/", Leer).RequerirPermiso("deposito.ver");
        grupo.MapPut("/", Guardar).RequerirPermiso("deposito.editar");
        grupo.MapGet("/ubicaciones", Ubicaciones).RequerirPermiso("deposito.ver");
    }

    private static async Task<IResult> Leer(Guid? plantaId, AppDbContext db, CancellationToken ct)
    {
        if (plantaId.HasValue && !await db.Plantas.AnyAsync(p => p.Id == plantaId && !p.Archivada, ct))
            return Results.NotFound();
        return Results.Ok(await Documento(db, ct, plantaId));
    }

    /// <summary>El plano como lo arma el editor. También lo usa el selector de ubicaciones de Stock.</summary>
    internal static async Task<object> Documento(AppDbContext db, CancellationToken ct, Guid? plantaId = null)
    {
        var piso = plantaId ?? Plano.IdUnico;
        var plano = await db.Planos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == piso, ct);
        // La ubicación de cada sector va como una zona propia, que no se dibuja: acá sólo aporta el código.
        var otrosPasillos = await db.Estanterias.Where(e => e.Activa && e.PlantaId != piso)
            .Select(e => e.Pasillo).Distinct().ToListAsync(ct);
        var codigosSectores = await db.Zonas.Where(x => x.PlantaId == piso).AsNoTracking().Where(z => z.SectorId != null)
            .ToDictionaryAsync(z => z.SectorId!.Value, z => z.Codigo, ct);
        return new
        {
            version = plano?.Version ?? 0,
            pasilloLibre = Enumerable.Range(1, 99).Except(otrosPasillos).FirstOrDefault(1),
            contenedores = await Contenedores.Leer(db, ct, piso),
            plano = plano is null ? null : new
            {
                plano.Nombre,
                plano.Ancho,
                plano.Largo,
                plano.Alto,
                plano.CroquisEscala,
                plano.CroquisX,
                plano.CroquisY,
                plano.CroquisOpacidad,
                contorno = Contorno.Leer(plano.Contorno),
                exclusiones = Perimetro.Leer(plano.Exclusiones),
            },
            croquis = plano?.CroquisTipo is null ? null : new { tipo = plano.CroquisTipo, anchoPx = plano.CroquisAnchoPx, altoPx = plano.CroquisAltoPx, huella = plano.CroquisHuella },
            sectores = (await db.Sectores.Where(x => x.PlantaId == piso).AsNoTracking().OrderBy(s => s.Nombre).ToListAsync(ct))
                .Select(s => new DatosSector(s.Id, s.Nombre, s.Color, s.X, s.Y, s.Ancho, s.Largo, s.Rotacion, codigosSectores.GetValueOrDefault(s.Id))).ToList(),
            estanterias = await db.Estanterias.Where(x => x.PlantaId == piso).AsNoTracking().Where(e => e.Activa).OrderBy(e => e.Pasillo).ThenBy(e => e.Numero)
                .Select(e => new DatosEstanteria(e.Id, e.Pasillo, e.Numero, e.X, e.Y, e.Rotacion, e.Ancho, e.Profundidad, e.Alto, e.Niveles, e.PosicionesPorNivel, e.SectorId, e.AnchoUtilCm, e.AlturaUtilCm, DistribucionRack.Leer(e.DistribucionInterna), Mobiliario.Leer(e.ConfiguracionMueble)))
                .ToListAsync(ct),
            zonas = await db.Zonas.Where(x => x.PlantaId == piso).AsNoTracking().Where(z => z.Activa && z.SectorId == null && z.Tipo != TipoZona.Sector).OrderBy(z => z.Codigo)
                .Select(z => new DatosZona(z.Id, z.Tipo, z.Nombre, z.Codigo, z.X, z.Y, z.Ancho, z.Largo, z.Rotacion)).ToListAsync(ct),
        };
    }

    private static async Task<IResult> Ubicaciones(Guid? plantaId, AppDbContext db, CancellationToken ct) =>
        Results.Ok(await db.Ubicaciones.AsNoTracking().Where(u => u.Activa && (plantaId == null || u.PlantaId == plantaId)).OrderBy(u => u.Codigo)
            .Select(u => new { u.Id, u.Codigo, u.EsContenedor, u.EstanteriaId, u.ZonaId, u.Nivel, u.Posicion, u.CaraB, impresa = u.CodigoImpreso == u.Codigo, u.ImpresaEn })
            .ToListAsync(ct));

    /// <summary>409 con motivo «version»: alguien guardó el plano o cambió el croquis después de que se leyó.</summary>
    internal static IResult VersionVieja() =>
        Results.Problem(statusCode: 409, title: "Otra persona guardó el plano mientras lo editabas. No se guardó nada: volvé a abrirlo para ver sus cambios.",
            extensions: new Dictionary<string, object?> { ["motivo"] = "version" });

    private static Dictionary<string, string[]> Validar(PedidoPlano p)
    {
        var errores = new Dictionary<string, List<string>>();
        void Error(string campo, string mensaje)
        {
            if (!errores.TryGetValue(campo, out var lista)) errores[campo] = lista = [];
            if (lista.Count < 5) lista.Add(mensaje);
        }
        static bool Medida(double v, double maximo) => double.IsFinite(v) && v > 0 && v <= maximo;
        static bool Coordenada(double v) => double.IsFinite(v) && Math.Abs(v) <= CoordenadaMaxima;

        if (p.Plano is not { } plano) { Error("plano", "Faltan los datos del plano."); return Cerrar(); }
        if (plano.Nombre?.Trim() is not { Length: > 0 and <= 100 }) Error("plano.nombre", "Escribí el nombre del plano (hasta 100 caracteres).");
        if (plano.Contorno is { } contorno)
        {
            if (Contorno.Error(Contorno.Redondear(contorno), MedidaMaxima) is { } error) Error("plano.contorno", error);
        }
        else if (!Medida(plano.Ancho, MedidaMaxima) || !Medida(plano.Largo, MedidaMaxima)) Error("plano", $"El ancho y el largo del depósito van de 0,1 a {MedidaMaxima} metros.");
        if (!Medida(plano.Alto, AltoMaximo)) Error("plano.alto", $"El alto del depósito va de 0,1 a {AltoMaximo} metros.");
        if (!Medida(plano.CroquisEscala, 10) || !Coordenada(plano.CroquisX) || !Coordenada(plano.CroquisY))
            Error("plano.croquis", "La escala o la posición del croquis no son válidas.");
        if (!double.IsFinite(plano.CroquisOpacidad) || plano.CroquisOpacidad is < 0 or > 1) Error("plano.croquis", "La opacidad del croquis va de 0 a 1.");

        var sectores = p.Sectores ?? [];
        if (errores.ContainsKey("plano.contorno")) return Cerrar();
        var perimetro = new Perimetro();
        if (perimetro.Preparar(plano, MedidaMaxima) is { } problema) { Error("plano.exclusiones", problema); return Cerrar(); }
        var estanterias = p.Estanterias ?? [];
        var zonas = p.Zonas ?? [];
        var ids = sectores.Select(s => s.Id).Concat(estanterias.Select(e => e.Id)).Concat(zonas.Select(z => z.Id)).ToList();
        if (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count) Error("ids", "Hay elementos sin identificador o repetidos.");

        foreach (var s in sectores)
        {
            if (s.Nombre?.Trim() is not { Length: > 0 and <= 50 }) Error("sectores", "Cada sector necesita un nombre de hasta 50 caracteres.");
            if (s.Color is null || !System.Text.RegularExpressions.Regex.IsMatch(s.Color, "^#[0-9a-fA-F]{6}$")) Error("sectores", $"El color del sector «{s.Nombre}» no es válido.");
            if (!Coordenada(s.X) || !Coordenada(s.Y) || !Medida(s.Ancho, MedidaMaxima) || !Medida(s.Largo, MedidaMaxima) || !double.IsFinite(s.Rotacion))
                Error("sectores", $"Las medidas del sector «{s.Nombre}» no son válidas.");
            if (s.Codigo?.Trim() is { Length: > 0 } codigoSector && CodigosUbicacion.ErrorCodigoZona(codigoSector.ToUpperInvariant()) is { } errorSector)
                Error("sectores", $"Sector «{s.Nombre}»: {errorSector}");
        }

        if (estanterias.Count > MaximoEstanterias) Error("estanterias", $"Puede haber hasta {MaximoEstanterias} estanterías.");
        var idsSectores = sectores.Select(s => s.Id).ToHashSet();
        var adicionales = 0L;
        foreach (var e in estanterias)
        {
            var codigo = CodigosUbicacion.DeEstanteria(Math.Clamp(e.Pasillo, 0, 99), Math.Clamp(e.Numero, 0, 99));
            if (e.Pasillo is < 1 or > CodigosUbicacion.MaximoPasillo || e.Numero is < 1 or > CodigosUbicacion.MaximoNumero)
                Error("estanterias", $"El pasillo y el número de estantería van de 1 a 99 ({codigo}).");
            if (e.Mueble?.Acceso is { } acceso)
            {
                if (!acceso.Valido(e)) Error("estanterias", $"{codigo}: revisá el pasillo B y la profundidad por nivel y posición.");
                else adicionales += acceso.Fondos.Count(f => f.Separado());
            }
            if (e.Mueble is { } mueble && (!mueble.Valido() || !Estaciones.Valida(e, mueble))) Error("estanterias", $"{codigo}: configuración de mobiliario inválida.");
            if (e.Mueble?.Almacena == false)
            {
                if (e.Niveles != 0 || e.PosicionesPorNivel != 0 || e.Distribucion != null || e.AnchoUtilCm != null || e.AlturaUtilCm != null)
                    Error("estanterias", $"{codigo}: una mesa no admite posiciones de almacenamiento.");
            }
            else
            {
                if (e.Niveles is < 1 or > CodigosUbicacion.MaximoNiveles) Error("estanterias", $"{codigo}: los niveles van de 1 a {CodigosUbicacion.MaximoNiveles}.");
                if (e.PosicionesPorNivel is < 1 or > CodigosUbicacion.MaximoPosiciones) Error("estanterias", $"{codigo}: las posiciones por nivel van de 1 a {CodigosUbicacion.MaximoPosiciones}.");
            }
            if (!Coordenada(e.X) || !Coordenada(e.Y) || !double.IsFinite(e.Rotacion) || !Medida(e.Ancho, 50) || !Medida(e.Profundidad, 50) || !Medida(e.Alto, AltoMaximo))
                Error("estanterias", $"{codigo}: las medidas no son válidas.");
            else if (!perimetro.Admite(e with { Rotacion = Giro(e.Rotacion) }))
                Error("estanterias", $"{codigo}: el mueble sale del perímetro o invade una exclusión.");
            if (e.AnchoUtilCm is double ancho && (!double.IsFinite(ancho) || ancho <= 0))
                Error("estanterias", $"{codigo}: el ancho útil debe ser mayor que cero.");
            if (e.AlturaUtilCm is double altura && (!double.IsFinite(altura) || altura <= 0))
                Error("estanterias", $"{codigo}: la altura útil debe ser mayor que cero.");
            if (e.Distribucion?.Nichos != null && (!e.Distribucion.Valida() || !e.Distribucion.Compatible(e)))
                Error("estanterias", $"{codigo}: revisá las medidas, límites, solapamientos y códigos de los nichos.");
            else if (e.Distribucion is { Nichos: null } distribucion && (!distribucion.Valida() || !distribucion.Compatible(e)))
                Error("estanterias", $"{codigo}: revisá la distribución interna y sus medidas positivas.");
            if (e.SectorId is { } sector && !idsSectores.Contains(sector)) Error("estanterias", $"{codigo}: el sector no existe.");
        }
        foreach (var repetida in estanterias.GroupBy(e => (e.Pasillo, e.Numero)).Where(g => g.Count() > 1))
            Error("estanterias", $"Hay {repetida.Count()} estanterías con el código {CodigosUbicacion.DeEstanteria(repetida.Key.Pasillo, repetida.Key.Numero)}.");
        if (adicionales + estanterias.Sum(DistribucionRack.Cantidad) > MaximoUbicaciones)
            Error("estanterias", $"Puede haber hasta {MaximoUbicaciones} ubicaciones en total.");

        foreach (var z in zonas)
        {
            if (z.Nombre?.Trim() is not { Length: > 0 and <= 50 }) Error("zonas", "Cada zona necesita un nombre de hasta 50 caracteres.");
            if (!Enum.IsDefined(z.Tipo) || z.Tipo == TipoZona.Sector) Error("zonas", $"La zona «{z.Nombre}» no tiene un tipo válido.");
            if (CodigosUbicacion.ErrorCodigoZona(z.Codigo?.Trim() ?? "") is { } error) Error("zonas", error);
            if (!Coordenada(z.X) || !Coordenada(z.Y) || !Medida(z.Ancho, MedidaMaxima) || !Medida(z.Largo, MedidaMaxima) || !double.IsFinite(z.Rotacion))
                Error("zonas", $"Las medidas de la zona «{z.Nombre}» no son válidas.");
        }
        // Los sectores y las zonas comparten códigos: los dos se escanean como una ubicación.
        foreach (var repetida in zonas.Select(z => z.Codigo).Concat(sectores.Select(s => s.Codigo)).Select(c => c?.Trim().ToUpperInvariant())
                     .Where(c => !string.IsNullOrEmpty(c)).GroupBy(c => c).Where(g => g.Count() > 1))
            Error("zonas", $"Hay {repetida.Count()} zonas o sectores con el código {repetida.Key}.");
        return Cerrar();

        Dictionary<string, string[]> Cerrar() => errores.ToDictionary(e => e.Key, e => e.Value.ToArray());
    }

    /// <summary>
    /// Cada sector tiene su ubicación: una zona que no se dibuja, con el nombre, las medidas y el giro del sector. Mover, girar
    /// o renombrar el sector no cambia su Id ni su código (el stock sigue ahí). La de un sector quitado queda inactiva, y si
    /// tiene mercadería el guardado se frena como con cualquier ubicación.
    /// </summary>
    private static void UbicacionesDeSectores(IEnumerable<DatosSector> sectores, List<Zona> zonas, IEnumerable<DatosZona> zonasPedidas, AppDbContext db, Guid piso, List<string> reservados)
    {
        var pedidos = sectores.ToList();
        var propias = zonas.Where(z => z.SectorId != null || z.Tipo == TipoZona.Sector).ToList();
        foreach (var z in propias.Where(z => z.Activa && (z.SectorId is not { } id || pedidos.All(s => s.Id != id)))) z.Activa = false;
        // Lo que ya está tomado: los códigos de las zonas y los de los sectores que lo traen o lo conservan.
        var usados = zonasPedidas.Select(z => z.Codigo!.Trim().ToUpperInvariant()).ToHashSet();
        usados.UnionWith(reservados);
        string? Conservado(DatosSector s) => s.Codigo?.Trim() is { Length: > 0 } c ? c.ToUpperInvariant() : propias.FirstOrDefault(z => z.SectorId == s.Id)?.Codigo;
        foreach (var s in pedidos) if (Conservado(s) is { } c) usados.Add(c);
        foreach (var s in pedidos)
        {
            var zona = propias.FirstOrDefault(z => z.SectorId == s.Id);
            if (zona is null) { db.Add(zona = new Zona { PlantaId = piso, SectorId = s.Id, Tipo = TipoZona.Sector }); zonas.Add(zona); }
            zona.Codigo = Conservado(s) ?? CodigosUbicacion.DeSector(s.Nombre!, usados);
            usados.Add(zona.Codigo);
            (zona.Nombre, zona.Activa) = (s.Nombre!.Trim(), true);
            (zona.X, zona.Y, zona.Ancho, zona.Largo, zona.Rotacion) = (s.X, s.Y, s.Ancho, s.Largo, Giro(s.Rotacion));
        }
    }

    /// <summary>Giro entre 0 y 360, sin decimales de más.</summary>
    private static double Giro(double grados) => Math.Round(((grados % 360) + 360) % 360, 2);

    private static async Task<IResult> Guardar(Guid? plantaId, PedidoPlano p, AppDbContext db, CancellationToken ct)
    {
        var errores = Validar(p);
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        // De a un guardado por vez: la versión se compara y se sube sin que nadie se meta en el medio.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({CerrojoPlano})", ct);

        var piso = plantaId ?? Plano.IdUnico;
        if (!await db.Plantas.AnyAsync(x => x.Id == piso && !x.Archivada, ct)) return Results.NotFound();
        var ids = (p.Sectores ?? []).Select(x => x.Id).Concat((p.Estanterias ?? []).Select(x => x.Id))
            .Concat((p.Zonas ?? []).Select(x => x.Id)).ToArray();
        if (await db.Sectores.AnyAsync(x => x.PlantaId != piso && ids.Contains(x.Id), ct)
            || await db.Estanterias.AnyAsync(x => x.PlantaId != piso && ids.Contains(x.Id), ct)
            || await db.Zonas.AnyAsync(x => x.PlantaId != piso && ids.Contains(x.Id), ct))
            return Results.Conflict(new { mensaje = "El elemento ya pertenece a otra planta." });
        var plano = await db.Planos.SingleOrDefaultAsync(x => x.Id == piso, ct);
        if ((plano?.Version ?? 0) != p.Version) return VersionVieja();
        if (plano is null) db.Add(plano = new Plano { Id = piso });
        var d = p.Plano!;
        plano.Nombre = d.Nombre!.Trim();
        var contorno = d.Contorno is null ? null : Contorno.Redondear(d.Contorno);
        plano.Contorno = Contorno.AGuardar(contorno);
        plano.Exclusiones = Perimetro.Serializar(d.Exclusiones);
        (plano.Ancho, plano.Largo, plano.Alto) = contorno is null ? (d.Ancho, d.Largo, d.Alto) : (contorno.Max(c => c.X), contorno.Max(c => c.Y), d.Alto);
        (plano.CroquisEscala, plano.CroquisX, plano.CroquisY, plano.CroquisOpacidad) = (d.CroquisEscala, d.CroquisX, d.CroquisY, d.CroquisOpacidad);

        var sectores = await db.Sectores.Where(x => x.PlantaId == piso).ToListAsync(ct);
        var pedidosSectores = (p.Sectores ?? []).ToDictionary(s => s.Id);
        db.Sectores.RemoveRange(sectores.Where(s => !pedidosSectores.ContainsKey(s.Id)));
        foreach (var s in pedidosSectores.Values)
        {
            var sector = sectores.FirstOrDefault(x => x.Id == s.Id);
            if (sector is null) db.Add(sector = new Sector { PlantaId = piso, Id = s.Id });
            (sector.Nombre, sector.Color) = (s.Nombre!.Trim(), s.Color!.ToLowerInvariant());
            (sector.X, sector.Y, sector.Ancho, sector.Largo, sector.Rotacion) = (s.X, s.Y, s.Ancho, s.Largo, Giro(s.Rotacion));
        }

        var estanterias = await db.Estanterias.Where(x => x.PlantaId == piso).ToListAsync(ct);
        var previos = estanterias.Where(e => e.Activa).ToDictionary(e => e.Id, e => Mobiliario.Leer(e.ConfiguracionMueble)?.Acceso);
        var pedidasEstanterias = (p.Estanterias ?? []).ToDictionary(e => e.Id);
        var huellas = pedidasEstanterias.Values.Select(e => e with { Rotacion = Giro(e.Rotacion) });
        if (ColisionesMuebles.Error(huellas, estanterias) is { } choque)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = [choque] });
        foreach (var quitada in estanterias.Where(e => e.Activa && !pedidasEstanterias.ContainsKey(e.Id))) quitada.Activa = false;
        foreach (var e in pedidasEstanterias.Values)
        {
            var estanteria = estanterias.FirstOrDefault(x => x.Id == e.Id);
            if (estanteria != null && (Mobiliario.Leer(estanteria.ConfiguracionMueble)?.Tipo ?? TipoMueble.Rack) != (e.Mueble?.Tipo ?? TipoMueble.Rack))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = ["El tipo de un mueble existente no se puede cambiar."] });
            if (estanteria is null) { db.Add(estanteria = new Estanteria { PlantaId = piso, Id = e.Id }); estanterias.Add(estanteria); }
            var previa = DistribucionRack.Leer(estanteria.DistribucionInterna);
            if (previa?.Nichos != null && e.Distribucion == null ||
                (e.Distribucion?.UltimoNicho ?? 0) < (previa?.UltimoNicho ?? 0))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = ["Recargá la distribución de nichos antes de guardar."] });
            if (e.Distribucion?.Nichos is { } nuevos)
            {
                var claves = previa?.Nichos?.Select(n => (n.Nivel, n.Posicion)).ToHashSet();
                if (nuevos.Any(n => n.Nivel > 20 && (n.Nivel - 21) * 99 + n.Posicion <= (previa?.UltimoNicho ?? 0)
                    && claves?.Contains((n.Nivel, n.Posicion)) != true))
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = ["No se puede reutilizar el código de un nicho retirado."] });
            }
            if (e.Distribucion == null && previa?.Tramos != null)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = ["Falta la configuración de tramos. Recargá el plano."] });
            estanteria.ConfiguracionMueble = e.Mueble?.Serializar();
            estanteria.Activa = true;
            (estanteria.Pasillo, estanteria.Numero, estanteria.Niveles, estanteria.PosicionesPorNivel, estanteria.SectorId) =
                (e.Pasillo, e.Numero, e.Niveles, e.PosicionesPorNivel, e.SectorId);
            (estanteria.X, estanteria.Y, estanteria.Rotacion) = (e.X, e.Y, Giro(e.Rotacion));
            (estanteria.Ancho, estanteria.Profundidad, estanteria.Alto) = (e.Ancho, e.Profundidad, e.Alto);
            (estanteria.AnchoUtilCm, estanteria.AlturaUtilCm) = (e.AnchoUtilCm, e.AlturaUtilCm);
            if (e.Distribucion is not null) estanteria.DistribucionInterna = e.Distribucion.Serializar();
        }

        var zonas = await db.Zonas.Where(x => x.PlantaId == piso).ToListAsync(ct);
        var pedidasZonas = (p.Zonas ?? []).ToDictionary(z => z.Id);
        foreach (var quitada in zonas.Where(z => z.Activa && z.SectorId == null && z.Tipo != TipoZona.Sector && !pedidasZonas.ContainsKey(z.Id))) quitada.Activa = false;
        foreach (var z in pedidasZonas.Values)
        {
            var zona = zonas.FirstOrDefault(x => x.Id == z.Id);
            if (zona is null) { db.Add(zona = new Zona { PlantaId = piso, Id = z.Id }); zonas.Add(zona); }
            zona.Activa = true;
            (zona.Tipo, zona.Nombre, zona.Codigo) = (z.Tipo, z.Nombre!.Trim(), z.Codigo!.Trim().ToUpperInvariant());
            (zona.X, zona.Y, zona.Ancho, zona.Largo, zona.Rotacion) = (z.X, z.Y, z.Ancho, z.Largo, Giro(z.Rotacion));
        }
        var reservados = await db.Ubicaciones.Where(u => u.EsContenedor || (u.Activa && u.PlantaId != piso)).Select(u => u.Codigo).ToListAsync(ct);
        UbicacionesDeSectores(pedidosSectores.Values, zonas, pedidasZonas.Values, db, piso, reservados);

        var deseadas = estanterias.Where(e => e.Activa).SelectMany(CodigosUbicacion.DeEstanteria)
            .Concat(zonas.Where(z => z.Activa).Select(CodigosUbicacion.DeZona)).ToDictionary(u => u.Clave);
        var existentes = await db.Ubicaciones.Where(u => u.PlantaId == piso && !u.EsContenedor).ToListAsync(ct);
        if (reservados.Intersect(deseadas.Values.Select(u => u.Codigo), StringComparer.OrdinalIgnoreCase).Any())
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["contenedores"] = ["Código ocupado por un contenedor u otra planta. Cambiá el pasillo o código."] });
        var cambios = PlanUbicaciones.Calcular(existentes, deseadas);
        // Una celda exclusiva puede conservar el código original. No cambiarla de lado con saldo.
        var sinAcceso = existentes.Where(u =>
        {
            if (!u.Activa || u.CaraB || u.EstanteriaId is not Guid id || !pedidasEstanterias.TryGetValue(id, out var pedido)) return false;
            var antes = previos.GetValueOrDefault(id)?.Cara(u.Nivel, u.Posicion, false) ?? "A";
            var ahora = pedido.Mueble?.Acceso?.Cara(u.Nivel, u.Posicion, false) ?? "A";
            return antes != "AB" && ahora != "AB" && antes != ahora;
        }).Select(u => u.Id).ToList();
        if (sinAcceso.Count > 0 && (await Saldos.Calcular(db, sinAcceso, ct: ct)).Count > 0)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["estanterias"] = ["Hay mercadería con acceso exclusivo por la otra cara. Movela antes de cambiar de lado."] });

        // Stock: con el mismo cerrojo que los movimientos, nadie guarda en una ubicación mientras se da de baja.
        var tocadas = cambios.Modificadas.Where(m => m.Ubicacion.Activa).ToList();
        var saldos = await Saldos.Calcular(db, tocadas.Select(m => m.Ubicacion.Id).ToList(), ct: ct);
        var conStock = await StockAfectado.Armar(db, tocadas, saldos, ct);
        // Lo que tiene mercadería no queda inactivo, aunque venga la confirmación: primero hay que moverla.
        if (conStock.Where(s => s.Nuevo is null).ToList() is { Count: > 0 } bloqueadas)
            return Results.Problem(statusCode: 409, title: "Hay mercadería en ubicaciones que quedarían inactivas. Movela antes de guardar.",
                extensions: new Dictionary<string, object?> { ["motivo"] = "stock", ["stock"] = bloqueadas });
        // Si sólo cambia el código, el stock sigue en la misma ubicación (va por Id): alcanza con confirmar.
        foreach (var s in conStock.Where(s => !cambios.Afectadas.Any(a => a.Anterior == s.Codigo)).DistinctBy(s => s.Codigo))
            cambios.Afectadas.Add(new EtiquetaAfectada(s.Codigo, s.Nuevo));
        var bajas = tocadas.Where(m => !m.Activa).Select(m => m.Ubicacion.Id).ToList();
        var sinFija = await db.Articulos.Where(a => a.UbicacionFijaId != null && bajas.Contains(a.UbicacionFijaId.Value)).ToListAsync(ct);
        if (cambios.Afectadas.Count > 0 && !p.ConfirmarReimpresion)
            return Results.Problem(statusCode: 409, title: "Este cambio modifica ubicaciones activas.",
                extensions: new Dictionary<string, object?>
                {
                    ["motivo"] = "reimprimir",
                    ["etiquetas"] = cambios.Afectadas.OrderBy(a => a.Anterior, StringComparer.Ordinal).ToList(),
                    ["stock"] = conStock,
                    ["fijas"] = sinFija.Select(a => new { a.Codigo, a.Nombre, a.Talle, a.Color, ubicacion = tocadas.First(m => m.Ubicacion.Id == a.UbicacionFijaId).Ubicacion.Codigo }),
                });
        // Una ubicación que deja de existir no puede seguir siendo la fija de nadie.
        foreach (var a in sinFija) a.UbicacionFijaId = null;

        var resumen = new
        {
            nuevas = cambios.Nuevas.Count,
            actualizadas = cambios.Modificadas.Count(m => m.Activa),
            inactivas = cambios.Modificadas.Count(m => !m.Activa),
        };
        plano.Version++;
        // El código es único entre las activas y la base lo controla fila por fila: si dos estanterías se intercambian el
        // número, primero se les pone un código provisorio y después el definitivo.
        foreach (var (ubicacion, _, _) in cambios.Modificadas) ubicacion.Codigo = $"~{ubicacion.Id:N}";
        await db.SaveChangesAsync(ct);
        foreach (var (ubicacion, codigo, activa) in cambios.Modificadas) (ubicacion.Codigo, ubicacion.Activa) = (codigo, activa);
        var ahora = DateTimeOffset.UtcNow;
        foreach (var nueva in cambios.Nuevas) { nueva.PlantaId = piso; nueva.CreadaEn = ahora; db.Add(nueva); }
        await db.SaveChangesAsync(ct);
        if (await Contenedores.Aplicar(db, p, ct, piso) is string errorContenedor)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["contenedores"] = [errorContenedor] });
        if (p.Contenedores?.Count > 0) await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { version = plano.Version, resumen.nuevas, resumen.actualizadas, resumen.inactivas });
    }
}

/// <summary>Qué hay que hacer con las ubicaciones para que coincidan con el plano.</summary>
/// <param name="Modificadas">Las existentes a las que les cambia el código o si están activas.</param>
public sealed record CambiosUbicaciones(List<Ubicacion> Nuevas, List<(Ubicacion Ubicacion, string Codigo, bool Activa)> Modificadas, List<EtiquetaAfectada> Afectadas);

public static class PlanUbicaciones
{
    /// <summary>
    /// Compara lo que hay con lo que el plano pide. Lo que ya existe conserva su Id (aunque cambie el código o vuelva a
    /// usarse una que estaba inactiva) y lo que sobra queda inactivo. Avisa las etiquetas pegadas que dejan de servir.
    /// </summary>
    public static CambiosUbicaciones Calcular(IReadOnlyList<Ubicacion> existentes, IReadOnlyDictionary<(Guid?, Guid?, int?, int?, bool), UbicacionDeseada> deseadas)
    {
        var nuevas = new List<Ubicacion>();
        var modificadas = new List<(Ubicacion, string, bool)>();
        var afectadas = new List<EtiquetaAfectada>();
        var porClave = existentes.ToDictionary(u => (u.EstanteriaId, u.ZonaId, u.Nivel, u.Posicion, u.CaraB));
        foreach (var u in existentes)
        {
            var deseada = deseadas.GetValueOrDefault((u.EstanteriaId, u.ZonaId, u.Nivel, u.Posicion, u.CaraB));
            var codigo = deseada?.Codigo ?? u.Codigo;
            var activa = deseada is not null;
            if (codigo == u.Codigo && activa == u.Activa) continue;
            modificadas.Add((u, codigo, activa));
            // También confirmar los cambios del rack aunque la etiqueta no esté impresa.
            if (u.Activa && (u.EstanteriaId != null || u.CodigoImpreso == u.Codigo))
                afectadas.Add(new(u.Codigo, activa ? codigo : null));
        }
        foreach (var d in deseadas.Values.Where(d => !porClave.ContainsKey(d.Clave)))
            nuevas.Add(new Ubicacion { EstanteriaId = d.EstanteriaId, ZonaId = d.ZonaId, Nivel = d.Nivel, Posicion = d.Posicion, CaraB = d.CaraB, Codigo = d.Codigo });
        return new(nuevas, modificadas, afectadas.OrderBy(a => a.Anterior, StringComparer.Ordinal).ToList());
    }
}
