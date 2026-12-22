using System.Security.Claims;

namespace Api.Shared.Permisos;

public static class Autorizacion
{
    public const string ClaimPermiso = "permiso";

    /// <summary>Exige un permiso. Uno que ningún módulo declara es un error de programación: falla al arrancar.</summary>
    public static TBuilder RequerirPermiso<TBuilder>(this TBuilder builder, string permiso) where TBuilder : IEndpointConventionBuilder
    {
        if (!CatalogoPermisos.Existe(permiso)) throw new ArgumentException($"Ningún módulo declara el permiso «{permiso}».");
        return builder.RequireAuthorization(p => p.RequireAuthenticatedUser().RequireClaim(ClaimPermiso, permiso));
    }

    public static TBuilder SoloAdministrador<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(p => p.RequireAuthenticatedUser().RequireRole(Perfiles.Administrador));

    public static Guid? IdUsuario(this ClaimsPrincipal usuario) =>
        Guid.TryParse(usuario.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
