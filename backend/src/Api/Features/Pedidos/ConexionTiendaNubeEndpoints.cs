using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record PedidoAplicacion(string? IdAplicacion, string? Secreto);
public sealed record PedidoActivar(bool Activa);

/// <summary>
/// La conexión con Tienda Nube, sólo para administradores: la aplicación (App ID y Client Secret), la autorización de la
/// tienda, el diagnóstico y la activación de la lectura. El secreto y el token nunca vuelven por la API.
/// </summary>
public static class ConexionTiendaNubeEndpoints
{
    public const string RutaCallback = "/api/tiendanube/callback";
    public const string CookieNavegador = "mororack.tiendanube";
    public static readonly TimeSpan VigenciaEstado = TimeSpan.FromMinutes(10);
    public static readonly string[] AlcancesNecesarios = ["read_orders", "read_products"];
    /// <summary>Sin una revisión exitosa en este tiempo, la pantalla avisa.</summary>
    public static readonly TimeSpan Atraso = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/tiendanube").WithTags("Tienda Nube");
        grupo.MapGet("/", Ver).SoloAdministrador();
        grupo.MapPut("/aplicacion", GuardarAplicacion).SoloAdministrador();
        grupo.MapPost("/conectar", Conectar).SoloAdministrador();
        // Vuelve de Tienda Nube en el navegador: sin sesión de administrador, redirige con el motivo en lugar de responder 401.
        grupo.MapGet("/callback", Callback).AllowAnonymous();
        grupo.MapPost("/diagnostico", HacerDiagnostico).SoloAdministrador();
        grupo.MapPut("/activa", Activar).SoloAdministrador();
        grupo.MapPost("/revisar", Revisar).SoloAdministrador();
        grupo.MapDelete("/conexion", Desconectar).SoloAdministrador();
        AplicacionAMedida.Mapear(grupo);
    }

    private static Task<ConexionTiendaNube?> Conexion(AppDbContext db, CancellationToken ct) => db.ConexionesTiendaNube.SingleOrDefaultAsync(ct);
    private static IResult Falla(TiendaNubeException ex) => Results.Problem(statusCode: 502, title: ex.Message);
    private static IResult Invalido(string campo, string mensaje) => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
    public static string Huella(string valor) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
    private static string Aleatorio() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>La dirección pública (la de Railway): para el callback y los webhooks. Sin configurar, la del pedido.</summary>
    private static string UrlPublica(HttpContext http, IConfiguration configuracion) =>
        (configuracion["TiendaNube:UrlPublica"] is { Length: > 0 } u ? u : $"{http.Request.Scheme}://{http.Request.Host}").TrimEnd('/');

    private static async Task<IResult> Ver(HttpContext http, AppDbContext db, SecretosTiendaNube secretos, IConfiguration configuracion, CancellationToken ct)
    {
        var c = await Conexion(db, ct) ?? new ConexionTiendaNube();
        var revision = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        var diagnostico = await db.DiagnosticosTiendaNube.AsNoTracking().OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        var url = UrlPublica(http, configuracion);
        var avisos = db.AvisosTiendaNube.AsNoTracking();
        return Results.Ok(new
        {
            c.IdAplicacion,
            secreto = secretos.Secreto(c) is null ? null : c.SecretoUltimos4,
            token = secretos.Token(c) is null ? null : c.TokenUltimos4,
            c.Modo, c.IdTienda, c.NombreTienda, c.Alcances, c.ConectadaEn, c.Activa,
            revision = revision is null ? null : new { revision.CargaInicialEn, revision.UltimaRevisionEn, revision.UltimaExitosaEn, revision.UltimoError },
            // Activa y sin una revisión exitosa en 15 minutos (o sin ninguna, después de un intento fallido).
            atrasada = c.Activa && revision is not null && (revision.UltimaExitosaEn is { } exitosa
                ? DateTimeOffset.UtcNow - exitosa > Atraso
                : revision.UltimoError is not null),
            diagnostico = diagnostico is null ? null : new
            {
                diagnostico.FechaHora, diagnostico.Usuario,
                resultado = JsonSerializer.Deserialize<JsonElement>(diagnostico.ResultadoJson),
                vigente = c.ConectadaEn is { } conectada && diagnostico.FechaHora >= conectada,
            },
            // Lo que se carga en el portal de socios de Tienda Nube (sólo para el modo OAuth).
            direcciones = new
            {
                callback = url + RutaCallback,
                webhooks = url + "/api/tiendanube/webhooks",
                privacidadTienda = url + "/api/tiendanube/privacidad/tienda",
                privacidadClientes = url + "/api/tiendanube/privacidad/clientes",
                privacidadDatos = url + "/api/tiendanube/privacidad/datos",
            },
            avisosPendientes = await avisos.CountAsync(a => a.ProcesadoEn == null, ct),
            avisosConError = await avisos.CountAsync(a => a.ProcesadoEn == null && a.Error != null, ct),
            pedidosDeDatos = await avisos.Where(a => a.Evento == "customers/data_request").OrderByDescending(a => a.Id).Take(20)
                .Select(a => new { a.RecibidoEn, a.PedidosJson }).ToListAsync(ct),
        });
    }

    private static async Task<IResult> GuardarAplicacion(PedidoAplicacion p, AppDbContext db, SecretosTiendaNube secretos, CancellationToken ct)
    {
        var id = p.IdAplicacion?.Trim() ?? "";
        if (id.Length is 0 or > 20 || !id.All(char.IsAsciiDigit)) return Invalido("idAplicacion", "El App ID es el número de la aplicación en el portal de socios.");
        var secreto = p.Secreto?.Trim();
        var c = await Conexion(db, ct);
        if (c is null) db.Add(c = new ConexionTiendaNube { Id = ConexionTiendaNube.IdUnico });
        if (string.IsNullOrEmpty(secreto) && secretos.Secreto(c) is null) return Invalido("secreto", "Falta el Client Secret.");
        if (!string.IsNullOrEmpty(secreto))
        {
            if (secreto.Length is < SecretosTiendaNube.LargoMinimo or > SecretosTiendaNube.LargoMaximo || secreto.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)))
                return Invalido("secreto", "Ese texto no parece un Client Secret. Copialo completo y sin espacios.");
            secretos.GuardarSecreto(c, secreto);
        }
        // Otra aplicación: el token de la anterior no sirve. El de una aplicación a medida no depende de esto.
        if (c.Modo == ModoConexionTiendaNube.Portal && c.IdAplicacion is not null && c.IdAplicacion != id) (c.TokenCifrado, c.TokenUltimos4, c.IdTienda, c.Alcances, c.ConectadaEn, c.Activa) = (null, null, null, null, null, false);
        c.IdAplicacion = id;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Un <c>state</c> nuevo, de un solo uso, que vence en 10 minutos, de esta persona y de esta sesión: se guarda su huella con
    /// el sello de la sesión y la huella de una cookie que recibe sólo este navegador.
    /// </summary>
    private static async Task<IResult> Conectar(HttpContext http, ClaimsPrincipal yo, AppDbContext db, SecretosTiendaNube secretos, ClienteTiendaNube cliente,
        CancellationToken ct)
    {
        var c = await Conexion(db, ct);
        if (c?.IdAplicacion is not { } app || secretos.Secreto(c) is null) return Results.Problem(statusCode: 409, title: "Primero cargá el App ID y el Client Secret.");
        var estado = Aleatorio();
        var navegador = Aleatorio();
        await db.EstadosAutorizacion.Where(e => e.VenceEn < DateTimeOffset.UtcNow).ExecuteDeleteAsync(ct);
        db.EstadosAutorizacion.Add(new EstadoAutorizacion
        {
            Huella = Huella(estado), HuellaNavegador = Huella(navegador), UsuarioId = yo.IdUsuario()!.Value, Sello = yo.FindFirstValue("sello") ?? "",
            VenceEn = DateTimeOffset.UtcNow + VigenciaEstado,
        });
        await db.SaveChangesAsync(ct);
        http.Response.Cookies.Append(CookieNavegador, navegador, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = RutaCallback, MaxAge = VigenciaEstado, IsEssential = true,
        });
        return Results.Ok(new { url = cliente.UrlAutorizacion(app, estado) });
    }

    private static async Task<IResult> Callback(string? code, string? state, HttpContext http, AppDbContext db, SecretosTiendaNube secretos,
        ClienteTiendaNube cliente, ILoggerFactory logs, CancellationToken ct)
    {
        var log = logs.CreateLogger("TiendaNube");
        IResult Volver(string resultado) => Results.Redirect($"/tienda-nube?{resultado}");
        var navegador = http.Request.Cookies[CookieNavegador];
        http.Response.Cookies.Delete(CookieNavegador, new CookieOptions { Path = RutaCallback });
        var yo = http.User;
        if (yo.Identity?.IsAuthenticated != true || !yo.IsInRole(Perfiles.Administrador)) return Volver("error=sesion");
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || string.IsNullOrEmpty(navegador)) return Volver("error=estado");

        // De un solo uso: se marca usado en la misma sentencia que lo busca, así dos llamadas con el mismo state no pasan las dos.
        var huella = Huella(state);
        var ahora = DateTimeOffset.UtcNow;
        var usuario = yo.IdUsuario();
        var sello = yo.FindFirstValue("sello") ?? "";
        var huellaNavegador = Huella(navegador);
        var marcados = await db.EstadosAutorizacion
            .Where(e => e.Huella == huella && e.UsadoEn == null && e.VenceEn > ahora && e.UsuarioId == usuario && e.Sello == sello && e.HuellaNavegador == huellaNavegador)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.UsadoEn, ahora), ct);
        if (marcados != 1)
        {
            log.LogWarning("Tienda Nube: se rechazó una autorización con un state inválido, vencido, ya usado o de otra sesión.");
            return Volver("error=estado");
        }

        var c = await Conexion(db, ct);
        if (c?.IdAplicacion is not { } app || secretos.Secreto(c) is not { } secreto) return Volver("error=aplicacion");
        TokenTiendaNube token;
        try { token = await cliente.Canjear(app, secreto, code, ct); }
        catch (TiendaNubeException ex)
        {
            log.LogWarning("Tienda Nube: no se pudo canjear el código ({Motivo}).", ex.Message);
            return Volver("error=canje");
        }
        var alcances = token.Alcances.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // Con un permiso de escritura, el de lectura va incluido.
        if (AlcancesNecesarios.Any(n => !alcances.Contains(n) && !alcances.Contains(n.Replace("read_", "write_"))))
            return Volver("error=alcances");
        if (c.IdTienda is { } anterior && anterior != token.IdTienda)
        {
            // Otra tienda: lo leído de la anterior no se mezcla.
            if (await db.Pedidos.AnyAsync(ct)) return Volver("error=otraTienda");
            c.Activa = false;
        }
        secretos.GuardarToken(c, token.Token);
        (c.Modo, c.IdTienda, c.Alcances, c.ConectadaEn) = (ModoConexionTiendaNube.Portal, token.IdTienda, token.Alcances, DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
        return Volver("conectada=1");
    }

    private static async Task<IResult> HacerDiagnostico(ClaimsPrincipal yo, AppDbContext db, SecretosTiendaNube secretos, ClienteTiendaNube cliente, CancellationToken ct)
    {
        var c = await Conexion(db, ct);
        if (c?.IdTienda is not { } tienda || secretos.Token(c) is not { } token) return Results.Problem(statusCode: 409, title: "Primero conectá la tienda.");
        ResultadoDiagnostico resultado;
        try { resultado = await Diagnostico.Hacer(db, cliente, tienda, token, ct); }
        catch (TiendaNubeException ex) { return Falla(ex); }
        db.DiagnosticosTiendaNube.Add(new DiagnosticoTiendaNube
        {
            FechaHora = resultado.FechaHora, Usuario = yo.FindFirstValue("usuario") ?? "", ResultadoJson = JsonSerializer.Serialize(resultado, Json),
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(resultado);
    }

    /// <summary>
    /// Prender la lectura pide un diagnóstico hecho después de conectar. Con OAuth y una dirección pública, da de alta los webhooks;
    /// con una aplicación a medida no (no hay Client Secret para verificar la firma): la fuente es la revisión cada 5 minutos.
    /// </summary>
    private static async Task<IResult> Activar(PedidoActivar p, AppDbContext db, LecturaTiendaNube lectura, ServicioTiendaNube servicio, IConfiguration configuracion,
        ILoggerFactory logs, CancellationToken ct)
    {
        var c = await Conexion(db, ct);
        if (c?.IdTienda is null || c.TokenCifrado is null) return Results.Problem(statusCode: 409, title: "Primero conectá la tienda.");
        if (p.Activa && !await db.DiagnosticosTiendaNube.AnyAsync(d => d.FechaHora >= c.ConectadaEn, ct))
            return Results.Problem(statusCode: 409, title: "Antes de activar, hacé el diagnóstico de los últimos pedidos.");
        c.Activa = p.Activa;
        await db.SaveChangesAsync(ct);
        var webhooks = 0;
        if (p.Activa && c.Modo == ModoConexionTiendaNube.Portal && configuracion["TiendaNube:UrlPublica"] is { Length: > 0 } url)
        {
            try { webhooks = await lectura.RegistrarWebhooks(url, ct); }
            catch (TiendaNubeException ex) { logs.CreateLogger("TiendaNube").LogWarning("No se pudieron dar de alta los webhooks ({Motivo}).", ex.Message); }
        }
        if (p.Activa) servicio.Despertar();
        return Results.Ok(new { webhooks });
    }

    private static async Task<IResult> Revisar(ServicioTiendaNube servicio, CancellationToken ct)
    {
        try { return await servicio.Ciclo(forzarRevision: true, ct) is { } r ? Results.Ok(r) : Results.Problem(statusCode: 409, title: "La lectura de pedidos no está activa."); }
        catch (TiendaNubeException ex) { return Falla(ex); }
    }

    private static async Task<IResult> Desconectar(AppDbContext db, CancellationToken ct)
    {
        if (await Conexion(db, ct) is not { } c) return Results.NoContent();
        (c.TokenCifrado, c.TokenUltimos4, c.Activa) = (null, null, false);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
