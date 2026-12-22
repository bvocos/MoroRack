using System.Security.Claims;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Usuarios;

public sealed record PedidoLogin(string? Usuario, string? Password);
public sealed record PedidoCambioPassword(string? PasswordActual, string? PasswordNueva);

/// <summary>Entrar, salir, cambiar la contraseña y validar la sesión en cada pedido.</summary>
public static class Sesion
{
    public const string PoliticaLogin = "login";
    public const int PasswordMinima = 8;
    public const int PasswordMaxima = 200;
    private const int MaxIntentos = 5;
    private static readonly TimeSpan Bloqueo = TimeSpan.FromMinutes(15);
    private const string ClaimSello = "sello";
    private const string ClaimCambiar = "cambiar_password";

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/sesion").WithTags("Sesión");
        grupo.MapPost("/entrar", Entrar).AllowAnonymous().RequireRateLimiting(PoliticaLogin);
        grupo.MapPost("/salir", async (HttpContext http) => { await http.SignOutAsync(); return Results.NoContent(); });
        grupo.MapGet("/", (ClaimsPrincipal p) => Results.Ok(Ficha(p)));
        grupo.MapPost("/password", CambiarPassword);
    }

    private static object Ficha(ClaimsPrincipal p) => new
    {
        id = p.IdUsuario(), nombre = p.Identity?.Name, usuario = p.FindFirstValue("usuario"), perfil = p.FindFirstValue(ClaimTypes.Role),
        permisos = p.FindAll(Autorizacion.ClaimPermiso).Select(c => c.Value), debeCambiarPassword = DebeCambiar(p),
    };

    private static bool DebeCambiar(ClaimsPrincipal p) => p.HasClaim(ClaimCambiar, "true");

    private static ClaimsPrincipal Principal(Usuario u)
    {
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, u.Id.ToString()), new(ClaimTypes.Name, u.Nombre), new("usuario", u.NombreUsuario),
            new(ClaimTypes.Role, u.Perfil), new(ClaimCambiar, u.DebeCambiarPassword ? "true" : "false"), new(ClaimSello, u.SelloSeguridad),
            .. CatalogoPermisos.Efectivos(u.Perfil, CatalogoPermisos.LeerAjustes(u.AjustesJson)).Select(x => new Claim(Autorizacion.ClaimPermiso, x)),
        ];
        return new(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }

    /// <summary>
    /// En cada pedido se lee a la persona de la base: si está inactiva o cambió su sello, la sesión se cierra (401). Si no,
    /// se usan su perfil y sus permisos de ahora, sin que tenga que volver a entrar.
    /// </summary>
    public static async Task Validar(CookieValidatePrincipalContext contexto)
    {
        var db = contexto.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var id = contexto.Principal?.IdUsuario();
        var usuario = id is null ? null : await db.Usuarios.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, contexto.HttpContext.RequestAborted);
        if (usuario is { Activo: true } && contexto.Principal!.FindFirstValue(ClaimSello) == usuario.SelloSeguridad)
        {
            contexto.ReplacePrincipal(Principal(usuario));
            return;
        }
        contexto.RejectPrincipal();
        await contexto.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    /// <summary>Con una contraseña provisoria sólo se puede ver la sesión, cambiarla o salir.</summary>
    public static async Task ExigirPasswordPropia(HttpContext http, RequestDelegate siguiente)
    {
        if (http.User.Identity?.IsAuthenticated == true && DebeCambiar(http.User) &&
            http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/api/sesion"))
        {
            await Results.Problem(statusCode: 403, title: "Cambio de contraseña requerido",
                detail: "Cambiá tu contraseña antes de continuar.").ExecuteAsync(http);
            return;
        }
        await siguiente(http);
    }

    private static Task Abrir(HttpContext http, Usuario u) =>
        http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(u),
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(12) });

    private static IResult Incorrectos() => Results.Problem(statusCode: 401, title: "Usuario o contraseña incorrectos.");

    private static async Task<IResult> Entrar(PedidoLogin pedido, AppDbContext db, IPasswordHasher<Usuario> hasher, HttpContext http, CancellationToken ct)
    {
        var nombre = pedido.Usuario?.Trim() ?? "";
        var password = pedido.Password ?? "";
        if (nombre.Length is 0 or > 100 || password.Length is 0 or > PasswordMaxima) return Incorrectos();
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.NombreUsuario == nombre && u.Activo, ct);
        if (usuario is null)
        {
            // El mismo trabajo que con un usuario real: el tiempo de respuesta no revela si existe.
            hasher.HashPassword(new Usuario(), password);
            return Incorrectos();
        }
        if (usuario.BloqueadoHasta > DateTimeOffset.UtcNow)
            return Results.Problem(statusCode: 429, title: "Demasiados intentos.", detail: "Esperá 15 minutos o pedile a un administrador que te cambie la contraseña.");
        if (hasher.VerifyHashedPassword(usuario, usuario.PasswordHash, password) == PasswordVerificationResult.Failed)
        {
            if (++usuario.IntentosFallidos >= MaxIntentos)
            {
                usuario.IntentosFallidos = 0;
                usuario.BloqueadoHasta = DateTimeOffset.UtcNow.Add(Bloqueo);
            }
            await db.SaveChangesAsync(ct);
            return Incorrectos();
        }
        usuario.IntentosFallidos = 0;
        usuario.BloqueadoHasta = null;
        await db.SaveChangesAsync(ct);
        await Abrir(http, usuario);
        return Results.Ok(Ficha(Principal(usuario)));
    }

    private static async Task<IResult> CambiarPassword(PedidoCambioPassword pedido, ClaimsPrincipal yo, AppDbContext db,
        IPasswordHasher<Usuario> hasher, HttpContext http, CancellationToken ct)
    {
        var id = yo.IdUsuario();
        var usuario = await db.Usuarios.SingleAsync(u => u.Id == id, ct);
        var nueva = pedido.PasswordNueva ?? "";
        if ((pedido.PasswordActual ?? "").Length > PasswordMaxima ||
            hasher.VerifyHashedPassword(usuario, usuario.PasswordHash, pedido.PasswordActual ?? "") == PasswordVerificationResult.Failed)
            return Error("passwordActual", "La contraseña actual no es correcta.");
        if (ErrorPassword(nueva) is { } error) return Error("passwordNueva", error);
        if (nueva == pedido.PasswordActual) return Error("passwordNueva", "La contraseña nueva tiene que ser distinta de la actual.");
        usuario.PasswordHash = hasher.HashPassword(usuario, nueva);
        usuario.DebeCambiarPassword = false;
        // Cierra las sesiones abiertas en otros equipos; la de éste se renueva con el sello nuevo.
        usuario.SelloSeguridad = Usuario.NuevoSello();
        await db.SaveChangesAsync(ct);
        await Abrir(http, usuario);
        return Results.Ok(Ficha(Principal(usuario)));
    }

    public static string? ErrorPassword(string password) =>
        password.Length is < PasswordMinima or > PasswordMaxima ? $"La contraseña tiene que tener entre {PasswordMinima} y {PasswordMaxima} caracteres." : null;

    private static IResult Error(string campo, string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
}
