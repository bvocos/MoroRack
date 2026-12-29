using Api.Shared.Database;
using Api.Shared.Modulos;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Auditoria;

/// <summary>Consulta de los cambios. Los registra <see cref="AppDbContext"/> al guardar cualquier <see cref="Entidad"/>.</summary>
public sealed class ModuloAuditoria : IModulo
{
    private static readonly TimeSpan Argentina = TimeSpan.FromHours(-3);

    public FichaModulo Ficha { get; } = new("auditoria", "Auditoría", "Quién cambió qué y cuándo.", 1, EstadoModulo.Disponible);
    public IReadOnlyList<AccionPermiso> Permisos { get; } = [new("ver", "Ver los cambios de todos")];

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion) { }

    public void Mapear(IEndpointRouteBuilder rutas) => rutas.MapGet("/api/auditoria", Listar).WithTags("Auditoría").RequerirPermiso("auditoria.ver");

    private static async Task<IResult> Listar(string? buscar, DateOnly? desde, DateOnly? hasta, int? pagina, AppDbContext db, CancellationToken ct)
    {
        const int porPagina = 30;
        var consulta = db.RegistrosAuditoria.AsNoTracking();
        // Las fechas son días de Argentina; Npgsql pide los instantes en UTC.
        if (desde is { } d) { var inicio = Dia(d); consulta = consulta.Where(r => r.FechaHora >= inicio); }
        if (hasta is { } h) { var fin = Dia(h.AddDays(1)); consulta = consulta.Where(r => r.FechaHora < fin); }
        if (!string.IsNullOrWhiteSpace(buscar))
        {
            var patron = $"%{buscar.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%";
            // El código de Dux no se muestra, pero se puede buscar: trae lo registrado sobre ese artículo.
            var porCodigo = db.Articulos.Where(a => EF.Functions.ILike(a.Codigo, patron)).Select(a => a.Id.ToString());
            consulta = consulta.Where(r => EF.Functions.ILike(r.Usuario, patron) || EF.Functions.ILike(r.Descripcion, patron) || EF.Functions.ILike(r.DetalleJson, patron)
                || r.Entidad == "Articulo" && porCodigo.Contains(r.EntidadId));
        }
        var total = await consulta.CountAsync(ct);
        var registros = await consulta.OrderByDescending(r => r.Id).Skip((Math.Clamp(pagina ?? 1, 1, 100_000) - 1) * porPagina).Take(porPagina)
            .Select(r => new { r.Id, r.FechaHora, r.Usuario, r.Accion, r.Entidad, r.Descripcion, r.DetalleJson }).ToListAsync(ct);
        return Results.Ok(new { total, porPagina, registros });
    }

    private static DateTimeOffset Dia(DateOnly fecha) => new DateTimeOffset(fecha.ToDateTime(TimeOnly.MinValue), Argentina).ToUniversalTime();
}
