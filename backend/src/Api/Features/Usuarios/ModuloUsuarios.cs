using System.Threading.RateLimiting;
using Api.Shared.Database;
using Api.Shared.Modulos;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

namespace Api.Features.Usuarios;

public sealed class ModuloUsuarios : IModulo
{
    public FichaModulo Ficha { get; } = new("usuarios", "Usuarios y permisos", "Quién entra y qué puede hacer cada uno.", 1, EstadoModulo.Disponible);

    // Sin permisos asignables: quien edita usuarios puede darse cualquier permiso, así que es sólo del Administrador.

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.AddScoped<IPasswordHasher<Usuario>, PasswordHasher<Usuario>>();
        servicios.AddDataProtection().SetApplicationName("MoroRack").PersistKeysToDbContext<AppDbContext>();
        servicios.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "mororack.sesion";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = Sesion.Validar;
        });
        // Por IP, además del bloqueo por usuario. Todo el depósito sale por la misma IP: por eso no es más bajo.
        servicios.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(Sesion.PoliticaLogin, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "sin-ip",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(5) }));
        });
    }

    public void Mapear(IEndpointRouteBuilder rutas)
    {
        Sesion.Mapear(rutas);
        Usuarios.Mapear(rutas);
    }
}
