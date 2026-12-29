using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Deposito;

/// <summary>Una etiqueta que salió bien: el Id de la ubicación y el código que tenía impreso.</summary>
public sealed record EtiquetaImpresa(Guid Id, string? Codigo);

public sealed record PedidoImpresas(List<EtiquetaImpresa>? Etiquetas);

/// <summary>Una que no se marcó: el código cambió entre imprimir y confirmar (Actual), o la ubicación ya no existe (null).</summary>
public sealed record EtiquetaNoMarcada(Guid Id, string? Codigo, string? Actual);

/// <summary>
/// Las etiquetas se imprimen desde el navegador con lo que está guardado. Acá se leen las ubicaciones con lo que hace falta
/// para la etiqueta, y se marcan como impresas sólo las que la persona confirma que salieron bien.
/// </summary>
public static class EtiquetasEndpoints
{
    public const int MaximoPorVez = 5000;

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/etiquetas", Leer).RequerirPermiso("deposito.etiquetas");
        grupo.MapPost("/etiquetas/impresas", MarcarImpresas).RequerirPermiso("deposito.etiquetas");
    }

    private static async Task<IResult> Leer(Guid? plantaId, AppDbContext db, CancellationToken ct)
    {
        var plano = await db.Planos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == (plantaId ?? Plano.IdUnico), ct);
        var sectores = await db.Sectores.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Nombre, ct);
        var estanterias = await db.Estanterias.AsNoTracking().Where(e => e.Activa).ToDictionaryAsync(e => e.Id, ct);
        var nichos = estanterias.Values.ToDictionary(e => e.Id,
            e => DistribucionRack.Leer(e.DistribucionInterna)?.Nichos?.ToLookup(n => (n.Nivel, n.Posicion)));
        var accesos = estanterias.ToDictionary(p => p.Key, p => Mobiliario.Leer(p.Value.ConfiguracionMueble)?.Acceso);
        var moviles = await db.Contenedores.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var zonas = await db.Zonas.AsNoTracking().Where(z => z.Activa).ToDictionaryAsync(z => z.Id, ct);
        var ubicaciones = await db.Ubicaciones.AsNoTracking().Where(u => u.Activa && u.PlantaId == (plantaId ?? Plano.IdUnico)).OrderBy(u => u.Codigo).ToListAsync(ct);
        var porId = ubicaciones.ToDictionary(u => u.Id);
        return Results.Ok(new
        {
            version = plano?.Version ?? 0,
            etiquetas = ubicaciones.Select(u =>
            {
                var movil = moviles.GetValueOrDefault(u.Id);
                var padre = movil?.NichoId is Guid id ? porId.GetValueOrDefault(id) : null;
                var e = (padre?.EstanteriaId ?? u.EstanteriaId) is { } ide ? estanterias.GetValueOrDefault(ide) : null;
                var acceso = e is null ? null : accesos[e.Id];
                var lugar = padre ?? u;
                var mapa = e is null ? null : nichos[e.Id];
                var nicho = lugar.Nivel is int nivel && lugar.Posicion is int posicion
                    ? mapa?[(nivel, posicion)].FirstOrDefault() : null;
                var z = u.ZonaId is { } idz ? zonas.GetValueOrDefault(idz) : null;
                return new
                {
                    u.Id,
                    u.Codigo,
                    estanteriaId = e?.Id,
                    contenedor = movil?.Tipo,
                    u.ZonaId,
                    lugar.Nivel,
                    padre = padre?.Codigo,
                    nicho = mapa != null,
                    nichoX = nicho?.X,
                    nichoZ = nicho?.Z,
                    contenedorX = movil?.X,
                    contenedorZ = movil?.Z,
                    posicion = lugar.Posicion % 100,
                    tramo = lugar.Posicion / 100 + 1,
                    cara = acceso?.Cara(lugar.Nivel, lugar.Posicion, lugar.CaraB),
                    pasilloB = acceso?.PasilloB,
                    pasillo = e?.Pasillo,
                    numero = e?.Numero,
                    niveles = e?.Niveles,
                    posiciones = e?.PosicionesPorNivel,
                    sector = e?.SectorId is { } ids ? sectores.GetValueOrDefault(ids) : null,
                    zona = z is null ? null : z.Tipo == TipoZona.Sector ? $"Sector {z.Nombre}" : z.Nombre,
                    // Pendiente: nunca se imprimió, o la pegada tiene un código viejo.
                    impresa = u.CodigoImpreso == u.Codigo,
                    u.CodigoImpreso,
                    u.ImpresaEn,
                };
            }),
        });
    }

    private static async Task<IResult> MarcarImpresas(PedidoImpresas pedido, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        var lista = pedido.Etiquetas ?? [];
        if (lista.Count is 0 or > MaximoPorVez)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["etiquetas"] = [$"Mandá de 1 a {MaximoPorVez} etiquetas."] });

        // Con el mismo cerrojo que el guardado del plano: nadie cambia los códigos mientras se comparan.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PlanoEndpoints.CerrojoPlano})", ct);
        var ids = lista.Select(e => e.Id).Distinct().ToList();
        var ubicaciones = await db.Ubicaciones.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);

        var ahora = DateTimeOffset.UtcNow;
        var marcadas = new List<string>();
        var noMarcadas = new List<EtiquetaNoMarcada>();
        foreach (var e in lista.DistinctBy(e => e.Id))
        {
            var u = ubicaciones.GetValueOrDefault(e.Id);
            // Lo impreso tiene que ser exactamente el código vigente: si cambió en el medio, esa etiqueta no sirve.
            if (u is { Activa: true } && string.Equals(u.Codigo, e.Codigo, StringComparison.Ordinal))
            {
                (u.CodigoImpreso, u.ImpresaEn) = (u.Codigo, ahora);
                marcadas.Add(u.Codigo);
            }
            else noMarcadas.Add(new(e.Id, e.Codigo, u is { Activa: true } ? u.Codigo : null));
        }

        // Las ubicaciones no pasan por la auditoría (son miles): queda un registro por tanda.
        if (marcadas.Count > 0)
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = ahora,
                UsuarioId = persona.IdUsuario(),
                Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = "Impresas",
                Entidad = "Etiquetas",
                EntidadId = "",
                Descripcion = $"{marcadas.Count} etiquetas impresas",
                DetalleJson = JsonSerializer.Serialize(new { codigos = marcadas }),
            });
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { marcadas = marcadas.Count, noMarcadas });
    }
}
