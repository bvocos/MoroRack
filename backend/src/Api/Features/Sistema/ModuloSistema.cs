using Api.Shared.Database;
using Api.Shared.Modulos;

namespace Api.Features.Sistema;

/// <summary>Estado del sistema y listado de módulos.</summary>
public sealed class ModuloSistema : IModulo
{
    public FichaModulo Ficha { get; } = new("sistema", "Base del sistema", "API, web, base de datos y publicación.", 0, EstadoModulo.Disponible);

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion) { }

    public void Mapear(IEndpointRouteBuilder rutas)
    {
        // Lo usa Railway: responde aunque la base esté caída, para no reiniciar la API por un problema ajeno.
        rutas.MapGet("/api/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
        rutas.MapGet("/api/sistema/estado", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(new { baseDeDatos = await db.Database.CanConnectAsync(ct) }));
        rutas.MapGet("/api/sistema/modulos", () => Results.Ok(CatalogoModulos.Fichas));
    }
}
