using System.Security.Claims;
using System.Text.Json;
using Api.Features.Pedidos;
using Api.Features.Productos.Dux;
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
    /// <summary>Un «Enviando» que quedó colgado (se cortó el proceso) se puede retomar, buscando antes en Dux.</summary>
    public static readonly TimeSpan EnviandoColgado = TimeSpan.FromMinutes(2);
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
        g.MapPost("/cargados-a-mano", CargadosAMano);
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
            consulta = consulta.Where(a => a.Estado != EstadoAjusteDux.Descartado && a.Estado != EstadoAjusteDux.Verificado && a.Estado != EstadoAjusteDux.CargadoAMano);
        var filas = await (from a in consulta
                           join c in db.ConteosTotales.AsNoTracking() on a.ConteoId equals c.Id
                           join ar in db.Articulos.AsNoTracking() on a.ArticuloId equals ar.Id
                           orderby a.CreadoEn descending
                           select new { a, c, ar }).Take(500).ToListAsync(ct);
        var config = await Config(db, ct);
        return Results.Ok(new
        {
            modo = config.Modo.ToString(),
            ajustes = filas.Select(f => new
            {
                id = f.a.Id, estado = f.a.Estado.ToString(), articuloId = f.ar.Id, nombre = f.ar.Visible(),
                f.ar.Talle, f.ar.Color, codItem = f.a.CodItem,
                dux = f.c.StockDux, pendiente = f.c.Pendiente, contado = f.c.ContadoDeposito + (f.c.ContadoLocal ?? 0),
                deposito = f.c.ContadoDeposito, local = f.c.ContadoLocal, diferencia = f.a.Diferencia,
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

    // ——— Descartar y cargados a mano ———

    private static async Task<IResult> Descartar(PedidoDescartarAjustes p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(p.Motivo) || p.Motivo.Length > 250) return Results.ValidationProblem(new Dictionary<string, string[]> { ["motivo"] = ["Escribí por qué se descarta (hasta 250 caracteres)."] });
        var ids = p.Ids ?? [];
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var hechos = 0;
        foreach (var id in ids.Distinct())
        {
            var n = await db.AjustesDux.Where(a => a.Id == id && (a.Estado == EstadoAjusteDux.Pendiente || a.Estado == EstadoAjusteDux.ContarDeNuevo || a.Estado == EstadoAjusteDux.Rechazado || a.Estado == EstadoAjusteDux.Simulado))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAjusteDux.Descartado).SetProperty(a => a.Motivo, $"Descartado por {usuario}: {p.Motivo.Trim()}"), ct);
            if (n == 0) continue;
            hechos++;
            await Auditar(db, persona, id, "Ajuste en Dux descartado", p.Motivo.Trim(), ct);
        }
        return Results.Ok(new { descartados = hechos });
    }

    /// <summary>Los que se exportaron al Excel de Dux y se cargaron a mano: quedan registrados y no se mandan.</summary>
    private static async Task<IResult> CargadosAMano(PedidoIdsAjustes p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var hechos = 0;
        foreach (var id in (p.Ids ?? []).Distinct())
        {
            var n = await db.AjustesDux.Where(a => a.Id == id && (a.Estado == EstadoAjusteDux.Simulado || a.Estado == EstadoAjusteDux.Rechazado))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAjusteDux.CargadoAMano).SetProperty(a => a.Motivo, $"Cargado a mano en Dux por {usuario}."), ct);
            if (n == 0) continue;
            hechos++;
            await Auditar(db, persona, id, "Ajuste en Dux cargado a mano", "Exportado al Excel y cargado a mano en Dux.", ct);
        }
        return Results.Ok(new { cargados = hechos });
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

    /// <summary>Toma el ajuste (de a uno: dos administradores o un doble clic no lo mandan dos veces), revisa, manda y verifica.</summary>
    public static async Task<ResultadoAjuste> Procesar(AppDbContext db, DuxCliente dux, TokenDux tokens, ClaimsPrincipal persona, ILogger log, Guid id,
        EstadoAjusteDux[] desde, bool buscarAntes, CancellationToken ct)
    {
        var usuario = persona.FindFirstValue("usuario") ?? "";
        var ahora = DateTimeOffset.UtcNow;
        var colgado = ahora - EnviandoColgado;
        // El paso a «Enviando» es una sola sentencia condicionada al estado: el segundo que llega no toma nada.
        var tomado = await db.AjustesDux
            .Where(a => a.Id == id && desde.Contains(a.Estado) && (a.Estado != EstadoAjusteDux.Enviando || a.EnviadoEn < colgado))
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAjusteDux.Enviando)
                .SetProperty(a => a.AprobadoPor, a => a.AprobadoPor ?? usuario).SetProperty(a => a.AprobadoEn, a => a.AprobadoEn ?? ahora), ct);
        var ajuste = await db.AjustesDux.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (ajuste is null) return new(id, "NoEncontrado", "No existe ese ajuste.");
        if (tomado == 0) return new(id, ajuste.Estado.ToString(), $"No se tomó: está {Texto(ajuste.Estado)} (puede que otro administrador ya lo esté mandando).");
        var conteo = await db.ConteosTotales.AsNoTracking().SingleAsync(c => c.Id == ajuste.ConteoId, ct);
        var articulo = await db.Articulos.AsNoTracking().SingleAsync(a => a.Id == ajuste.ArticuloId, ct);
        var config = await db.ConfiguracionesAjustesDux.AsNoTracking().SingleOrDefaultAsync(ct) ?? new ConfiguracionAjustesDux();
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);

        async Task<ResultadoAjuste> Quedar(EstadoAjusteDux estado, string mensaje)
        {
            ajuste.Estado = estado;
            ajuste.Motivo = mensaje;
            await db.SaveChangesAsync(ct);
            await Auditar(db, persona, ajuste.Id, $"Ajuste en Dux: {Texto(estado)}", $"{articulo.Visible()} · {mensaje}", ct);
            return new(ajuste.Id, estado.ToString(), mensaje);
        }

        if (tokens.Obtener(conexion) is not { } token || conexion?.IdDeposito is not { } deposito)
            return await Quedar(buscarAntes ? EstadoAjusteDux.SinConfirmar : EstadoAjusteDux.Pendiente, "Dux no está conectado o no tiene depósito elegido.");

        try
        {
            // Lo que pudo haber quedado registrado: se busca por su código antes de cualquier otra cosa.
            if (buscarAntes && await BuscarPorCodigo(dux, token, ajuste, deposito, ct) is { } yaEsta)
                return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, yaEsta, Quedar, ct);

            if (ahora - conteo.FechaHora > VigenciaConteo)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, "El conteo tiene más de 24 horas: contá de nuevo.");
            var stock = await dux.StockDe(token, ajuste.CodItem, ajuste.IdDetItem, deposito, ct);
            if (stock is null) return await Quedar(EstadoAjusteDux.Pendiente, "Dux no informa stock de este producto ahora: no se puede revisar.");
            if (stock != conteo.StockDux)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"El stock de Dux cambió desde el conteo (de {conteo.StockDux:0.###} a {stock:0.###}): puede haber una venta o un ajuste. Contá de nuevo.");
            var pendiente = (await Comparacion.Pendiente(db, ct)).GetValueOrDefault(ajuste.ArticuloId);
            if (pendiente != conteo.Pendiente)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"Cambió lo pagado sin retirar desde el conteo (de {conteo.Pendiente:0.###} a {pendiente:0.###}). Contá de nuevo.");
            if (await PosteriorAlConteo(dux, token, ajuste, conteo, deposito, ct) is { } posterior)
                return await Quedar(EstadoAjusteDux.ContarDeNuevo, $"Hay un ingreso o egreso de este producto en Dux posterior al conteo (n.º {posterior}). Contá de nuevo.");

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
                            (a.Estado == EstadoAjusteDux.Verificado || a.Estado == EstadoAjusteDux.Revisar || a.Estado == EstadoAjusteDux.SinConfirmar || a.Estado == EstadoAjusteDux.Enviando), ct))
                        return await Quedar(EstadoAjusteDux.Pendiente, "En modo Prueba ya se mandó el único ajuste de prueba: pasá a Activo o volvé a Simulación.");
                    break;
            }
            if (config.IdSucursal is not { } sucursal || config.IdPersonal is not { } personal)
                return await Quedar(EstadoAjusteDux.Pendiente, "Elegí la sucursal y el personal de Dux en la pantalla Dux.");

            ajuste.Modo = config.Modo;
            ajuste.EnviadoEn = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            var cuerpo = new Dictionary<string, object?>
            {
                ["id_sucursal"] = sucursal, ["id_deposito"] = deposito, ["id_personal"] = personal,
                ["fecha"] = FechaArgentina(ajuste.EnviadoEn.Value).ToString("yyyy-MM-dd"),
                ["cod_externo"] = ajuste.CodExterno,
                ["observaciones"] = $"Ajuste por conteo en MoroRack ({conteo.Usuario}, aprobado por {ajuste.AprobadoPor})",
                ["items"] = new[]
                {
                    ajuste.IdDetItem is { } det
                        ? new Dictionary<string, object> { ["cod_item"] = ajuste.CodItem, ["id_det_item"] = det, ["tipo"] = tipo, ["cantidad"] = cantidad }
                        : new Dictionary<string, object> { ["cod_item"] = ajuste.CodItem, ["tipo"] = tipo, ["cantidad"] = cantidad },
                },
            };
            var envio = await dux.CrearIngresoEgreso(token, cuerpo, ct);
            log.LogInformation("Ajuste {Codigo} en Dux: {Resultado} ({Estado}).", ajuste.CodExterno, envio.Resultado, envio.Estado);
            switch (envio.Resultado)
            {
                case ResultadoEnvioDux.Registrado:
                    return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, envio.Id!.Value, Quedar, ct);
                case ResultadoEnvioDux.Rechazado:
                    return await Quedar(EstadoAjusteDux.Rechazado, Explicar(envio));
                default:
                    // No se sabe: se busca por el código. Si está, se verifica; si no, queda para reintentar (que vuelve a buscar).
                    if (await BuscarPorCodigo(dux, token, ajuste, deposito, ct) is { } encontrado)
                        return await Verificar(db, dux, token, persona, ajuste, articulo, deposito, encontrado, Quedar, ct);
                    return await Quedar(EstadoAjusteDux.SinConfirmar,
                        $"No se sabe si Dux lo registró ({envio.Mensaje}) y todavía no aparece. «Reintentar» lo busca de nuevo antes de mandarlo.");
            }
        }
        catch (DuxException ex)
        {
            // Una lectura falló. Si ya se había mandado, no se sabe; si no, vuelve a esperar.
            return await Quedar(ajuste.EnviadoEn is null ? EstadoAjusteDux.Pendiente : EstadoAjusteDux.SinConfirmar, $"No se pudo leer Dux: {ex.Message}");
        }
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

    /// <summary>Un ingreso o egreso de ese producto (y variante) registrado en Dux después del conteo, que no sea de MoroRack.</summary>
    private static async Task<long?> PosteriorAlConteo(DuxCliente dux, string token, AjusteDux ajuste, ConteoTotal conteo, long deposito, CancellationToken ct)
    {
        var lista = await dux.Movimientos(token, FechaArgentina(conteo.FechaHora), FechaArgentina(DateTimeOffset.UtcNow), deposito, null, ajuste.CodItem, ct);
        foreach (var m in lista.Where(m => m.CodExterno != ajuste.CodExterno && (m.Registrado is null || m.Registrado > conteo.FechaHora)))
        {
            var detalle = await dux.Movimiento(token, m.Id, ct);
            if (detalle is null || (detalle.Registrado is { } r && r <= conteo.FechaHora)) continue;
            if (detalle.Items.Any(i => string.Equals(i.CodItem, ajuste.CodItem, StringComparison.OrdinalIgnoreCase) && i.IdDetItem == ajuste.IdDetItem)) return m.Id;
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
        EstadoAjusteDux.CargadoAMano => "cargado a mano",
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
