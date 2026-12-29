using System.Security.Claims;
using System.Text.Json;
using Api.Features.Pedidos;
using Api.Features.Productos.Dux;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Productos;

public sealed record PedidoIdsAjustes(List<Guid>? Ids);
public sealed record PedidoDescartarAjustes(List<Guid>? Ids, string? Motivo);
public sealed record PedidoConfiguracionAjustes(string? Modo, long? IdSucursal, string? Sucursal, long? IdPersonal, string? Personal, bool Confirmar);

/// <summary>
/// Los ajustes de stock en Dux: la única escritura en Dux (autorizada el 28/12/2026, sólo para ajustes aprobados por un
/// Administrador). Se manda la diferencia como INGRESO o EGRESO, nunca el total, con un <c>cod_externo</c> único. Antes de
/// mandar se relee Dux: si cambió el stock o lo pagado sin retirar, si hay un ingreso o egreso posterior al conteo, o si el
/// conteo tiene más de 24 horas, se pide contar de nuevo. Ante un 503, un corte o una respuesta dudosa se busca el código en
/// Dux antes de reintentar: nunca se manda dos veces. En Simulación no sale ningún POST.
/// </summary>
public static class AjustesDux
{
    public static readonly TimeSpan VigenciaConteo = TimeSpan.FromHours(24);
    /// <summary>Lo más que puede durar una aprobación una vez tomada (lecturas, POST y verificación): después se corta sola.</summary>
    public static readonly TimeSpan ProcesoMaximo = TimeSpan.FromMinutes(3);
    /// <summary>
    /// Un «Enviando» tomado hace más que esto quedó colgado (se cortó el proceso) y se puede retomar, buscando antes en Dux.
    /// Es mayor que <see cref="ProcesoMaximo"/>: mientras el primero pueda seguir, nadie más lo toma.
    /// </summary>
    public static readonly TimeSpan EnviandoColgado = TimeSpan.FromMinutes(10);
    /// <summary>Lo que un conteo nuevo del mismo artículo reemplaza (no está en Dux ni puede estar saliendo).</summary>
    public static readonly EstadoAjusteDux[] Reemplazables = [EstadoAjusteDux.Pendiente, EstadoAjusteDux.ContarDeNuevo, EstadoAjusteDux.Rechazado, EstadoAjusteDux.Simulado];
    /// <summary>Diferencia grande: 5 unidades o más, o el 20 % de lo que esperaba Dux.</summary>
    public const decimal DiferenciaGrande = 5;
    public const decimal ProporcionGrande = 0.2m;
    private static readonly TimeZoneInfo Argentina = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Argentina Standard Time" : "America/Argentina/Buenos_Aires");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string CodigoExterno(Guid id) => $"MORORACK-AJ-{id:N}";
    public static DateOnly FechaArgentina(DateTimeOffset f) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(f, Argentina).DateTime);

    public static bool EsGrande(decimal diferencia, decimal? esperado) =>
        Math.Abs(diferencia) >= DiferenciaGrande || (esperado is > 0 && Math.Abs(diferencia) >= ProporcionGrande * esperado.Value);

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var g = rutas.MapGroup("/api/dux/ajustes").WithTags("Ajustes en Dux").SoloAdministrador();
        g.MapGet("/", Listar);
        g.MapGet("/configuracion", Configuracion);
        g.MapGet("/opciones", Opciones);
        g.MapPut("/configuracion", Configurar);
        g.MapPost("/aprobar", Aprobar);
        g.MapPost("/descartar", Descartar);
        g.MapPost("/reintentar", Reintentar);
    }

    private static async Task<ConfiguracionAjustesDux> Config(AppDbContext db, CancellationToken ct)
    {
        var c = await db.ConfiguracionesAjustesDux.SingleOrDefaultAsync(ct);
        if (c is not null) return c;
        c = new ConfiguracionAjustesDux();
        db.ConfiguracionesAjustesDux.Add(c);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.Entry(c).State = EntityState.Detached; c = await db.ConfiguracionesAjustesDux.SingleAsync(ct); }
        return c;
    }

    // ——— Lista y configuración ———

    private static async Task<IResult> Listar(string? estado, AppDbContext db, CancellationToken ct)
    {
        var consulta = db.AjustesDux.AsNoTracking();
        if (!string.IsNullOrEmpty(estado) && estado != "todos")
        {
            if (!Enum.TryParse<EstadoAjusteDux>(estado, true, out var e)) return Results.BadRequest();
            consulta = consulta.Where(a => a.Estado == e);
        }
        else if (estado != "todos")
            consulta = consulta.Where(a => a.Estado != EstadoAjusteDux.Descartado && a.Estado != EstadoAjusteDux.Verificado);
        var filas = await (from a in consulta
                           join c in db.ConteosTotales.AsNoTracking() on a.ConteoId equals c.Id
                           join ar in db.Articulos.AsNoTracking() on a.ArticuloId equals ar.Id
                           orderby a.CreadoEn descending
                           select new { a, c, ar }).Take(500).ToListAsync(ct);
        var config = await Config(db, ct);
        // Las líneas sin emparejar no entran en lo pagado sin retirar: se muestran para resolverlas antes de aprobar.
        var sinEmparejar = await db.Pedidos.AsNoTracking().CountAsync(p => !p.Cancelado && (p.Estado != EstadoPedido.Despachado || p.SalioSinRegistrar)
            && p.Lineas.Any(l => l.Vigente && l.ArticuloId == null && l.Estado != EstadoLinea.NoSeArma), ct);
        var revision = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        var colgado = DateTimeOffset.UtcNow - EnviandoColgado;
        return Results.Ok(new
        {
            modo = config.Modo.ToString(),
            pedidosSinEmparejar = sinEmparejar,
            tiendaNubeRevisadaEn = revision?.UltimaExitosaEn,
            ajustes = filas.Select(f => new
            {
                id = f.a.Id, estado = f.a.Estado.ToString(), articuloId = f.ar.Id, nombre = f.ar.Visible(),
                f.ar.Talle, f.ar.Color, codItem = f.a.CodItem,
                dux = f.c.StockDux, pendiente = f.c.Pendiente, contado = f.c.ContadoDeposito + (f.c.ContadoLocal ?? 0),
                deposito = f.c.ContadoDeposito, local = f.c.ContadoLocal, vendidasSinSalir = f.c.VendidasSinSalir, diferencia = f.a.Diferencia,
                aviso = f.a.Diferencia > 0 ? "Puede haber ventas sin despachar: el conteo da más que Dux. Revisá Mercado Libre y el local antes de aprobar." : null,
                trabado = f.a.Estado == EstadoAjusteDux.Enviando && (f.a.TomadoEn == null || f.a.TomadoEn < colgado),
                tipo = f.a.Diferencia > 0 ? "INGRESO" : "EGRESO", cantidad = Math.Abs(f.a.Diferencia),
                grande = EsGrande(f.a.Diferencia, f.c.StockDux + f.c.Pendiente),
                contadoPor = f.c.Usuario, contadoEn = f.c.FechaHora, vencido = DateTimeOffset.UtcNow - f.c.FechaHora > VigenciaConteo,
                f.a.AprobadoPor, f.a.AprobadoEn, modoEnvio = f.a.Modo?.ToString(), f.a.EnviadoEn, f.a.IdIngresoEgreso, f.a.Motivo,
                f.a.StockEsperado, f.a.StockVerificado, f.a.CodExterno,
            }),
        });
    }

    private static async Task<IResult> Configuracion(AppDbContext db, CancellationToken ct)
    {
        var c = await Config(db, ct);
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
        return Results.Ok(new
        {
            modo = c.Modo.ToString(), c.IdSucursal, c.Sucursal, c.IdPersonal, c.Personal, idDeposito = conexion?.IdDeposito, deposito = conexion?.Deposito,
            c.ModificadoEn, c.ModificadoPor,
        });
    }

    /// <summary>Sucursales y personal de Dux, para elegir con cuáles se cargan los ajustes. Sólo lectura.</summary>
    private static async Task<IResult> Opciones(AppDbContext db, DuxCliente dux, TokenDux tokens, CancellationToken ct)
    {
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
        if (tokens.Obtener(conexion) is not { } token) return Results.Problem(statusCode: 409, title: "Conectá Dux primero.");
        try
        {
            var sucursales = await dux.Sucursales(token, null, ct);
            var personales = await dux.Personales(token, ct);
            return Results.Ok(new
            {
                sucursales = sucursales.Datos.Select(s => new { id = s.IdSucursal, nombre = s.Sucursal }),
                personales = personales.Datos.Select(p => new { id = p.IdPersonal, nombre = p.Nombre }),
            });
        }
        catch (DuxException ex) { return Results.Problem(statusCode: 502, title: ex.Tipo == TipoErrorDux.Prohibido ? "El token de Dux no tiene permiso para leer sucursales o personal." : ex.Message); }
    }

    private static async Task<IResult> Configurar(PedidoConfiguracionAjustes p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var c = await Config(db, ct);
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var cambios = new Dictionary<string, object?>();
        if (p.Modo is not null)
        {
            if (!Enum.TryParse<ModoAjustesDux>(p.Modo, true, out var modo)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["modo"] = ["Simulacion, Prueba o Activo."] });
            if (modo != c.Modo)
            {
                if (!p.Confirmar) return Results.Problem(statusCode: 409, title: "Confirmá el cambio de modo.", extensions: new Dictionary<string, object?> { ["motivo"] = "confirmar" });
                if (modo != ModoAjustesDux.Simulacion && (p.IdSucursal ?? c.IdSucursal) is null || modo != ModoAjustesDux.Simulacion && (p.IdPersonal ?? c.IdPersonal) is null)
                    return Results.Problem(statusCode: 409, title: "Elegí la sucursal y el personal de Dux antes de salir de Simulación.");
                cambios["Modo"] = new { antes = c.Modo.ToString(), ahora = modo.ToString() };
                c.Modo = modo;
            }
        }
        if (p.IdSucursal is { } s && s != c.IdSucursal) { cambios["Sucursal"] = new { antes = c.Sucursal, ahora = p.Sucursal }; (c.IdSucursal, c.Sucursal) = (s, Recortar(p.Sucursal)); }
        if (p.IdPersonal is { } pe && pe != c.IdPersonal) { cambios["Personal"] = new { antes = c.Personal, ahora = p.Personal }; (c.IdPersonal, c.Personal) = (pe, Recortar(p.Personal)); }
        if (cambios.Count == 0) return await Configuracion(db, ct);
        (c.ModificadoEn, c.ModificadoPor) = (DateTimeOffset.UtcNow, usuario);
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            Accion = "Ajustes en Dux", Entidad = "ConfiguracionAjustesDux", EntidadId = c.Id.ToString(), UsuarioId = persona.IdUsuario(), Usuario = usuario,
            FechaHora = DateTimeOffset.UtcNow,
            Descripcion = cambios.TryGetValue("Modo", out _) ? $"Modo de los ajustes en Dux: {c.Modo}" : "Sucursal o personal de los ajustes en Dux",
            DetalleJson = JsonSerializer.Serialize(cambios, Json),
        });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Results.Problem(statusCode: 409, title: "Otro administrador cambió la configuración: volvé a cargarla."); }
        return await Configuracion(db, ct);
    }

    private static string? Recortar(string? t) => t is null ? null : t.Length > 200 ? t[..200] : t;

    // ——— Descartar ———

    private static async Task<IResult> Descartar(PedidoDescartarAjustes p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(p.Motivo) || p.Motivo.Length > 250) return Results.ValidationProblem(new Dictionary<string, string[]> { ["motivo"] = ["Escribí por qué se descarta (hasta 250 caracteres)."] });
        var ids = p.Ids ?? [];
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var hechos = 0;
        foreach (var id in ids.Distinct())
        {
            // Lo tomado que no se mandó también: si su proceso sigue, no pasa la comprobación de la toma y no manda nada.
            var n = await db.AjustesDux.Where(a => a.Id == id && (Reemplazables.Contains(a.Estado) || (a.Estado == EstadoAjusteDux.Enviando && a.EnviadoEn == null)))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAjusteDux.Descartado).SetProperty(a => a.Motivo, $"Descartado por {usuario}: {p.Motivo.Trim()}"), ct);
            if (n == 0) continue;
            hechos++;
            await Auditar(db, persona, id, "Ajuste en Dux descartado", p.Motivo.Trim(), ct);
        }
        return Results.Ok(new { descartados = hechos });
    }

    // ——— Aprobar y mandar ———

    public sealed record ResultadoAjuste(Guid Id, string Estado, string Mensaje);

    private static async Task<IResult> Aprobar(PedidoIdsAjustes p, AppDbContext db, DuxCliente dux, TokenDux tokens, ClaimsPrincipal persona, ILoggerFactory registro, CancellationToken ct)
    {
        var resultados = new List<ResultadoAjuste>();
        foreach (var id in (p.Ids ?? []).Distinct())
            resultados.Add(await Procesar(db, dux, tokens, persona, registro.CreateLogger("AjustesDux"), id, [EstadoAjusteDux.Pendiente, EstadoAjusteDux.Rechazado], buscarAntes: false, ct));
        return Results.Ok(new { resultados });
    }

    /// <summary>Lo que quedó sin confirmar (o colgado al mandar): primero se busca en Dux; sólo si no está, se manda.</summary>
    private static async Task<IResult> Reintentar(PedidoIdsAjustes p, AppDbContext db, DuxCliente dux, TokenDux tokens, ClaimsPrincipal persona, ILoggerFactory registro, CancellationToken ct)
    {
        var resultados = new List<ResultadoAjuste>();
        foreach (var id in (p.Ids ?? []).Distinct())
            resultados.Add(await Procesar(db, dux, tokens, persona, registro.CreateLogger("AjustesDux"), id, [EstadoAjusteDux.SinConfirmar, EstadoAjusteDux.Enviando], buscarAntes: true, ct));
        return Results.Ok(new { resultados });
    }

    /// <summary>
    /// Toma el ajuste y lo revisa, manda y verifica. La toma es una sola sentencia, bajo el cerrojo del stock (el mismo que
    /// los conteos): sólo se toma si es del último conteo del artículo y no hay otro ajuste de ese artículo mandándose o sin
    /// confirmar, así dos aprobaciones a la vez o un doble clic no mandan dos. Una vez tomado, sigue aunque se cierre el
    /// navegador (con su propio plazo, <see cref="ProcesoMaximo"/>), y justo antes del POST se comprueba que la toma siga siendo suya.
    /// </summary>
    public static async Task<ResultadoAjuste> Procesar(AppDbContext db, DuxCliente dux, TokenDux tokens, ClaimsPrincipal persona, ILogger log, Guid id,
        EstadoAjusteDux[] desde, bool buscarAntes, CancellationToken ct)
    {
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var ahora = DateTimeOffset.UtcNow;
        var colgado = ahora - EnviandoColgado;
        var toma = Guid.NewGuid();
        int tomado;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await StockEndpoints.Cerrar(db, ct);
            tomado = await db.AjustesDux
                .Where(a => a.Id == id && desde.Contains(a.Estado) && (a.Estado != EstadoAjusteDux.Enviando || a.TomadoEn == null || a.TomadoEn < colgado)
                    && a.ConteoId == db.ConteosTotales.Where(c => c.ArticuloId == a.ArticuloId).OrderByDescending(c => c.FechaHora).Select(c => c.Id).FirstOrDefault()
                    && !db.AjustesDux.Any(o => o.ArticuloId == a.ArticuloId && o.Id != a.Id && (o.Estado == EstadoAjusteDux.Enviando || o.Estado == EstadoAjusteDux.SinConfirmar)))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAjusteDux.Enviando).SetProperty(a => a.Toma, toma).SetProperty(a => a.TomadoEn, ahora)
                    .SetProperty(a => a.AprobadoPor, a => a.AprobadoPor ?? usuario).SetProperty(a => a.AprobadoEn, a => a.AprobadoEn ?? ahora), ct);
            await tx.CommitAsync(ct);
        }
        var ajuste = await db.AjustesDux.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (ajuste is null) return new(id, "NoEncontrado", "No existe ese ajuste.");
        if (tomado == 0) return new(id, ajuste.Estado.ToString(), await PorQueNoSeTomo(db, ajuste, ct));

        // Desde acá, el proceso no depende del navegador: sigue aunque se corte el pedido, hasta su propio plazo.
        using var plazo = new CancellationTokenSource(ProcesoMaximo);
        var pt = plazo.Token;
        var conteo = await db.ConteosTotales.AsNoTracking().SingleAsync(c => c.Id == ajuste.ConteoId, pt);
        var articulo = await db.Articulos.AsNoTracking().SingleAsync(a => a.Id == ajuste.ArticuloId, pt);
        var config = await db.ConfiguracionesAjustesDux.AsNoTracking().SingleOrDefaultAsync(pt) ?? new ConfiguracionAjustesDux();
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(pt);

        async Task<ResultadoAjuste> Quedar(EstadoAjusteDux estado, string mensaje)
        {
            ajuste.Estado = estado;
            ajuste.Motivo = mensaje;
            ajuste.Toma = null;
            try { await db.SaveChangesAsync(CancellationToken.None); }
            catch (DbUpdateConcurrencyException)
            {
                // Otro proceso lo retomó (se dio por colgado): lo que diga ése es lo que vale.
                db.ChangeTracker.Clear();
                var actual = await db.AjustesDux.AsNoTracking().SingleAsync(a => a.Id == id, CancellationToken.None);
                return new(id, actual.Estado.ToString(), "Otro proceso retomó este ajuste: se dejó lo que hizo ése.");
            }
            await Auditar(db, persona, ajuste.Id, $"Ajuste en Dux: {Texto(estado)}", $"{articulo.Visible()} · {mensaje}", CancellationToken.None);
            return new(ajuste.Id, estado.ToString(), mensaje);
        }

        if (tokens.Obtener(conexion) is not { } token || conexion?.IdDeposito is not { } deposito)
            return await Quedar(ajuste.EnviadoEn is null ? EstadoAjusteDux.Pendiente : EstadoAjusteDux.SinConfirmar, "Dux no está conectado o no tiene depósito elegido.");

        try
        {
            // Lo que pudo haber quedado registrado: se busca por su código antes de cualquier otra cosa.
            if (buscarAntes && await BuscarPorCodigo(dux, token, ajuste, deposito, pt) is { } yaEsta)
                return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, yaEsta, Quedar, pt);

            if (ahora - conteo.FechaHora > VigenciaConteo)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, "El conteo tiene más de 24 horas: contá de nuevo.");
            if (conteo.MovimientosDux is null)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, "Al contar no se pudieron leer los movimientos de Dux de ese día: no se puede saber si hubo otro después. Contá de nuevo.");
            // Las líneas de pedidos sin emparejar no están en lo pagado sin retirar: Tienda Nube tiene que haberse revisado bien después del conteo.
            var revision = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(pt);
            if (revision?.UltimaExitosaEn is not { } revisada || revisada <= conteo.FechaHora)
                return await Quedar(EstadoAjusteDux.Pendiente, "Tienda Nube no se revisó con éxito después del conteo: esperá la próxima revisión (o «Actualizar ahora» en Pedidos) y aprobá de nuevo.");
            var stock = await dux.StockDe(token, ajuste.CodItem, ajuste.IdDetItem, deposito, pt);
            if (stock is null) return await Quedar(EstadoAjusteDux.Pendiente, "Dux no informa stock de este producto ahora: no se puede revisar.");
            if (stock != conteo.StockDux)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"El stock de Dux cambió desde el conteo (de {conteo.StockDux:0.###} a {stock:0.###}): puede haber una venta o un ajuste. Contá de nuevo.");
            var pendiente = (await Comparacion.Pendiente(db, pt)).GetValueOrDefault(ajuste.ArticuloId);
            if (pendiente != conteo.Pendiente)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"Cambió lo pagado sin retirar desde el conteo (de {conteo.Pendiente:0.###} a {pendiente:0.###}). Contá de nuevo.");
            if (await PosteriorAlConteo(dux, token, ajuste, conteo, deposito, pt) is { } posterior)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"Hay {posterior} de este producto en Dux posterior al conteo. Contá de nuevo.");

            ajuste.StockEsperado = stock + ajuste.Diferencia;
            var tipo = ajuste.Diferencia > 0 ? "INGRESO" : "EGRESO";
            var cantidad = Math.Abs(ajuste.Diferencia);
            switch (config.Modo)
            {
                case ModoAjustesDux.Simulacion:
                    ajuste.Modo = ModoAjustesDux.Simulacion;
                    return await Quedar(EstadoAjusteDux.Simulado, $"Simulación: no se mandó nada. Se habría mandado un {tipo} de {cantidad:0.###} (Dux pasaría de {stock:0.###} a {ajuste.StockEsperado:0.###}).");
                case ModoAjustesDux.Prueba:
                    if (cantidad != 1)
                        return await Quedar(EstadoAjusteDux.Pendiente, "En modo Prueba sólo se manda un ajuste de una unidad.");
                    if (await db.AjustesDux.AnyAsync(a => a.Id != ajuste.Id && a.Modo == ModoAjustesDux.Prueba && a.EnviadoEn != null &&
                            (a.Estado == EstadoAjusteDux.Verificado || a.Estado == EstadoAjusteDux.Revisar || a.Estado == EstadoAjusteDux.SinConfirmar || a.Estado == EstadoAjusteDux.Enviando), pt))
                        return await Quedar(EstadoAjusteDux.Pendiente, "En modo Prueba ya se mandó el único ajuste de prueba: pasá a Activo o volvé a Simulación.");
                    break;
            }
            if (config.IdSucursal is not { } sucursal || config.IdPersonal is not { } personal)
                return await Quedar(EstadoAjusteDux.Pendiente, "Elegí la sucursal y el personal de Dux en la pantalla Dux.");

            // Justo antes de mandar: la toma tiene que seguir siendo de este proceso. Se guarda EnviadoEn en la misma sentencia.
            var enviado = DateTimeOffset.UtcNow;
            var sigue = await db.AjustesDux.Where(a => a.Id == id && a.Estado == EstadoAjusteDux.Enviando && a.Toma == toma)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.EnviadoEn, enviado).SetProperty(a => a.Modo, config.Modo)
                    .SetProperty(a => a.StockEsperado, ajuste.StockEsperado), pt);
            if (sigue == 0)
            {
                db.ChangeTracker.Clear();
                var actual = await db.AjustesDux.AsNoTracking().SingleAsync(a => a.Id == id, CancellationToken.None);
                log.LogWarning("Ajuste {Codigo}: la toma dejó de ser de este proceso antes de mandar; no se mandó.", ajuste.CodExterno);
                return new(id, actual.Estado.ToString(), "Este ajuste dejó de estar tomado por esta aprobación (otro lo retomó o lo reemplazó un conteo): no se mandó.");
            }
            await db.Entry(ajuste).ReloadAsync(CancellationToken.None);
            var cuerpo = new Dictionary<string, object?>
            {
                ["id_sucursal"] = sucursal, ["id_deposito"] = deposito, ["id_personal"] = personal,
                ["fecha"] = FechaArgentina(enviado).ToString("yyyy-MM-dd"),
                ["cod_externo"] = ajuste.CodExterno,
                ["observaciones"] = $"Ajuste por conteo en MoroRack ({conteo.Usuario}, aprobado por {ajuste.AprobadoPor})",
                ["items"] = new[]
                {
                    ajuste.IdDetItem is { } det
                        ? new Dictionary<string, object> { ["cod_item"] = ajuste.CodItem, ["id_det_item"] = det, ["tipo"] = tipo, ["cantidad"] = cantidad }
                        : new Dictionary<string, object> { ["cod_item"] = ajuste.CodItem, ["tipo"] = tipo, ["cantidad"] = cantidad },
                },
            };
            var envio = await dux.CrearIngresoEgreso(token, cuerpo, pt);
            log.LogInformation("Ajuste {Codigo} en Dux: {Resultado} ({Estado}).", ajuste.CodExterno, envio.Resultado, envio.Estado);
            switch (envio.Resultado)
            {
                case ResultadoEnvioDux.Registrado:
                    return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, envio.Id!.Value, Quedar, pt);
                case ResultadoEnvioDux.Limitado:
                    // Dux no lo procesó: no se reintenta acá (esperar podría pasar el plazo de colgado y saldrían dos).
                    ajuste.EnviadoEn = null;
                    return await Quedar(EstadoAjusteDux.Pendiente, "Dux respondió 429 (límite de pedidos): no lo registró. Aprobalo de nuevo en un rato.");
                case ResultadoEnvioDux.Rechazado:
                    ajuste.EnviadoEn = null;
                    return await Quedar(EstadoAjusteDux.Rechazado, Explicar(envio));
                default:
                    // No se sabe: se busca por el código. Si está, se verifica; si no, queda para reintentar (que vuelve a buscar).
                    if (await BuscarPorCodigo(dux, token, ajuste, deposito, pt) is { } encontrado)
                        return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, encontrado, Quedar, pt);
                    return await Quedar(EstadoAjusteDux.SinConfirmar,
                        $"No se sabe si Dux lo registró ({envio.Mensaje}) y todavía no aparece. «Buscar en Dux y reintentar» lo busca de nuevo antes de mandarlo.");
            }
        }
        catch (DuxException ex)
        {
            // Una lectura falló. Si ya se había mandado, no se sabe; si no, vuelve a esperar.
            return await Quedar(ajuste.EnviadoEn is null ? EstadoAjusteDux.Pendiente : EstadoAjusteDux.SinConfirmar, $"No se pudo leer Dux: {ex.Message}");
        }
        catch (OperationCanceledException) when (plazo.IsCancellationRequested)
        {
            return await Quedar(ajuste.EnviadoEn is null ? EstadoAjusteDux.Pendiente : EstadoAjusteDux.SinConfirmar,
                ajuste.EnviadoEn is null ? "Dux tardó demasiado en responder: no se mandó nada. Aprobalo de nuevo." : "Dux tardó demasiado en responder después de mandarlo: «Buscar en Dux y reintentar» lo busca antes de volver a mandar.");
        }
    }

    /// <summary>Por qué un ajuste no se pudo tomar.</summary>
    private static async Task<string> PorQueNoSeTomo(AppDbContext db, AjusteDux ajuste, CancellationToken ct)
    {
        var ultimo = await db.ConteosTotales.AsNoTracking().Where(c => c.ArticuloId == ajuste.ArticuloId).OrderByDescending(c => c.FechaHora).Select(c => c.Id).FirstOrDefaultAsync(ct);
        if (ultimo != ajuste.ConteoId) return "Hay un conteo más nuevo de este producto: vale sólo el último.";
        if (await db.AjustesDux.AnyAsync(o => o.ArticuloId == ajuste.ArticuloId && o.Id != ajuste.Id && (o.Estado == EstadoAjusteDux.Enviando || o.Estado == EstadoAjusteDux.SinConfirmar), ct))
            return "Hay otro ajuste de este producto mandándose o sin confirmar: resolvelo primero con «Buscar en Dux y reintentar».";
        return $"No se tomó: está {Texto(ajuste.Estado)} (puede que otro administrador ya lo esté mandando).";
    }

    private static string Explicar(EnvioDux e) => e.Estado switch
    {
        403 => "Dux respondió 403: al token le falta el permiso «Ingresos/egresos de stock» (escritura). Pedile al administrador de Dux que lo agregue al usuario del token y volvé a aprobar.",
        409 => $"Dux respondió 409: stock insuficiente para el egreso ({e.Mensaje}). Revisá el stock en Dux (puede haber una venta o un ajuste) y contá de nuevo.",
        401 => "Dux rechazó el token: cargá uno nuevo en la pantalla Dux y volvé a aprobar.",
        429 => "Dux siguió limitando los pedidos: no se registró. Volvé a aprobar en un rato.",
        _ => $"Dux lo rechazó ({e.Estado}): {e.Mensaje}",
    };

    private static async Task<long?> BuscarPorCodigo(DuxCliente dux, string token, AjusteDux ajuste, long deposito, CancellationToken ct)
    {
        var desde = FechaArgentina(ajuste.EnviadoEn ?? ajuste.CreadoEn).AddDays(-1);
        var hasta = FechaArgentina(DateTimeOffset.UtcNow);
        var encontrados = await dux.Movimientos(token, desde, hasta, deposito, ajuste.CodExterno, null, ct);
        return encontrados.FirstOrDefault(m => m.CodExterno == ajuste.CodExterno) is { Id: > 0 } m ? m.Id : null;
    }

    /// <summary>Lo que Dux tenía ese día al contar: los números de los ingresos/egresos y de los ajustes de stock de ese producto.</summary>
    public sealed record MovimientosConocidos(List<long> IngresosEgresos, List<long> Ajustes);

    /// <summary>
    /// Al contar: los ingresos/egresos y ajustes de stock de ese producto de ese día (Dux da sólo la fecha, sin hora). Null si
    /// no se pudieron leer: entonces el ajuste no se puede aprobar.
    /// </summary>
    public static async Task<string?> MovimientosDelDia(AppDbContext db, DuxCliente dux, TokenDux tokens, Articulo articulo, ILogger log, CancellationToken ct)
    {
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
        if (tokens.Obtener(conexion) is not { } token || conexion?.IdDeposito is not { } deposito) return null;
        var hoy = FechaArgentina(DateTimeOffset.UtcNow);
        try
        {
            var ingresos = (await dux.Movimientos(token, hoy, hoy, deposito, null, articulo.Codigo, ct)).Select(m => m.Id).ToList();
            var ajustes = await dux.AjustesDeStock(token, hoy, hoy, deposito, articulo.Codigo, ct);
            return JsonSerializer.Serialize(new MovimientosConocidos(ingresos, ajustes), Json);
        }
        catch (DuxException ex)
        {
            log.LogWarning("No se pudieron leer los movimientos de Dux al contar: {Motivo}", ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Un ingreso/egreso o un ajuste de stock de ese producto (y variante) que no estaba al contar y no es de MoroRack. Como
    /// Dux da sólo la fecha, se comparan los números: uno nuevo del mismo día (o de los siguientes) es posterior al conteo.
    /// </summary>
    private static async Task<string?> PosteriorAlConteo(DuxCliente dux, string token, AjusteDux ajuste, ConteoTotal conteo, long deposito, CancellationToken ct)
    {
        var conocidos = JsonSerializer.Deserialize<MovimientosConocidos>(conteo.MovimientosDux!, Json) ?? new([], []);
        var (desde, hasta) = (FechaArgentina(conteo.FechaHora), FechaArgentina(DateTimeOffset.UtcNow));
        bool EsEste(string? cod, long? det) => string.Equals(cod, ajuste.CodItem, StringComparison.OrdinalIgnoreCase) && det == ajuste.IdDetItem;
        foreach (var m in await dux.Movimientos(token, desde, hasta, deposito, null, ajuste.CodItem, ct))
        {
            if (m.CodExterno == ajuste.CodExterno || conocidos.IngresosEgresos.Contains(m.Id)) continue;
            if (await dux.Movimiento(token, m.Id, ct) is { } detalle && detalle.Items.Any(i => EsEste(i.CodItem, i.IdDetItem))) return $"un ingreso o egreso (n.º {m.Id})";
        }
        foreach (var a in await dux.AjustesDeStock(token, desde, hasta, deposito, ajuste.CodItem, ct))
        {
            if (conocidos.Ajustes.Contains(a)) continue;
            if ((await dux.DetallesDeAjuste(token, a, ct)).Any(i => EsEste(i.CodItem, i.IdDetItem))) return $"un ajuste de stock (n.º {a})";
        }
        return null;
    }

    /// <summary>Después de mandarlo: se relee el movimiento y el stock en Dux, y se comprueba que haya quedado como se esperaba.</summary>
    private static async Task<ResultadoAjuste> Verificar(AppDbContext db, DuxCliente dux, string token, ClaimsPrincipal persona, AjusteDux ajuste, Articulo articulo,
        long deposito, long idDux, Func<EstadoAjusteDux, string, Task<ResultadoAjuste>> quedar, CancellationToken ct)
    {
        ajuste.IdIngresoEgreso = idDux;
        ajuste.EnviadoEn ??= DateTimeOffset.UtcNow;
        var tipo = ajuste.Diferencia > 0 ? "INGRESO" : "EGRESO";
        var cantidad = Math.Abs(ajuste.Diferencia);
        var movimiento = await dux.Movimiento(token, idDux, ct);
        var item = movimiento?.Items.FirstOrDefault(i => string.Equals(i.CodItem, ajuste.CodItem, StringComparison.OrdinalIgnoreCase) && i.IdDetItem == ajuste.IdDetItem);
        if (movimiento is null || item is null || item.Tipo != tipo || item.Cantidad != cantidad || movimiento.Items.Count != 1)
            return await quedar(EstadoAjusteDux.Revisar, $"Dux lo registró (n.º {idDux}), pero el movimiento no coincide con lo mandado ({tipo} {cantidad:0.###}): revisalo en Dux.");
        var stock = await dux.StockDe(token, ajuste.CodItem, ajuste.IdDetItem, deposito, ct);
        ajuste.StockVerificado = stock;
        if (ajuste.StockEsperado is { } esperado && stock != esperado)
            return await quedar(EstadoAjusteDux.Revisar, $"Dux lo registró (n.º {idDux}), pero ahora informa {stock:0.###} y se esperaba {esperado:0.###}: puede haber una venta en el medio. Revisalo.");
        return await quedar(EstadoAjusteDux.Verificado, $"Registrado en Dux (n.º {idDux}): {tipo} de {cantidad:0.###}. Dux quedó en {stock:0.###}.");
    }

    private static string Texto(EstadoAjusteDux e) => e switch
    {
        EstadoAjusteDux.Pendiente => "pendiente",
        EstadoAjusteDux.Descartado => "descartado",
        EstadoAjusteDux.ContarDeNuevo => "para contar de nuevo",
        EstadoAjusteDux.Enviando => "mandándose",
        EstadoAjusteDux.SinConfirmar => "sin confirmar",
        EstadoAjusteDux.Verificado => "registrado y verificado",
        EstadoAjusteDux.Revisar => "para revisar",
        EstadoAjusteDux.Rechazado => "rechazado por Dux",
        EstadoAjusteDux.Simulado => "simulado",
        _ => e.ToString(),
    };

    private static async Task Auditar(AppDbContext db, ClaimsPrincipal persona, Guid id, string accion, string descripcion, CancellationToken ct)
    {
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            Accion = accion, Entidad = "AjusteDux", EntidadId = id.ToString(), UsuarioId = persona.IdUsuario(), Usuario = persona.FindFirstValue("usuario") ?? "",
            FechaHora = DateTimeOffset.UtcNow, Descripcion = descripcion.Length > 500 ? descripcion[..500] : descripcion, DetalleJson = "{}",
        });
        await db.SaveChangesAsync(ct);
    }
}
