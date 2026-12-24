using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public static partial class PedidosEndpoints
{
    public sealed record LecturaSalida(Guid PedidoId, int Version, string[] Codigos);
    public sealed record SolicitudSalida(string Accion, LecturaSalida[] Pedidos, Guid? ZonaId = null,
        string? Transportista = null, string? Seguimiento = null, string? Motivo = null);
    private sealed record ZonaSalida(Guid Id, string Codigo, string Nombre);
    private sealed record Salida(string Transportista, string? Seguimiento, string Responsable,
        DateTimeOffset Fecha, ZonaSalida? Zona);
    private sealed record EventoSalida(string Accion, string[] Bultos, string Responsable, DateTimeOffset Fecha,
        string? Motivo, ZonaSalida? Zona, Salida? Salida);

    internal static bool TieneSalidas(Pedido p) =>
        p.EmbalajeJson != null && EstadoEmbalaje(p)?.Salidas.Count > 0;

    private static object? ResumenDespacho(Pedido p)
    {
        if (p.Estado is not (EstadoPedido.Controlado or EstadoPedido.Despachado)
            || p.EmbalajeJson == null || EstadoEmbalaje(p) is not { } e) return null;
        return new {
            e.Version, e.Zona, e.IncidenciaSalida, e.Salidas, e.HistorialSalida,
            pendientes = e.Bultos.Select(b => b.Codigo).Except(e.Salidas.Keys),
            parcial = e.Salidas.Count > 0 && e.Salidas.Count < e.Bultos.Count
        };
    }

    private static IQueryable<Zona> ZonasActivas(AppDbContext db) =>
        db.Zonas.Where(z => z.Activa && z.Tipo != TipoZona.Cuarentena);

    private static async Task<IResult> ZonasDespacho(AppDbContext db, CancellationToken ct) =>
        Results.Ok(await ZonasActivas(db).OrderBy(z => z.Nombre)
            .Select(z => new ZonaSalida(z.Id, z.Codigo, z.Nombre)).ToListAsync(ct));

    private static Task<IResult> Despachar(Guid id, SolicitudSalida solicitud, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct) =>
        solicitud.Pedidos is [ { } lectura ] && lectura.PedidoId == id
            ? DespacharLote(solicitud, yo, db, ct)
            : Task.FromResult<IResult>(Invalido("pedidos", "Verificá el pedido seleccionado."));

    private static async Task<IResult> DespacharLote(SolicitudSalida solicitud, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var accion = solicitud.Accion;
        var lote = solicitud.Pedidos;
        var motivo = solicitud.Motivo?.Trim();
        var transporte = solicitud.Transportista?.Trim();
        var seguimiento = solicitud.Seguimiento?.Trim();
        if (accion is not ("salida" or "zona" or "incidencia" or "resolver" or "anular")
            || lote is not { Length: > 0 and <= 100 } || lote.Any(l => l == null || l.Codigos == null)
            || lote.DistinctBy(l => l.PedidoId).Count() != lote.Length)
            return Invalido("pedidos", "Revisá los pedidos del lote (máximo 100).");
        if (accion is "resolver" or "anular" && !yo.HasClaim(Autorizacion.ClaimPermiso, "pedidos.resolvercontrol"))
            return Results.Forbid();
        if (accion is "incidencia" or "resolver" or "anular" && (string.IsNullOrEmpty(motivo) || motivo.Length > 300))
            return Invalido("motivo", "Indicá el motivo en hasta 300 caracteres.");
        if (accion == "salida" && (string.IsNullOrEmpty(transporte) || transporte.Length > 100 || seguimiento?.Length > 150))
            return Invalido("transportista", "Indicá el transporte y revisá el seguimiento.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        var ids = lote.Select(l => l.PedidoId).ToArray();
        var pedidos = await db.Pedidos.Include(p => p.Lineas).Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var zonas = await ZonasActivas(db).Select(z => new ZonaSalida(z.Id, z.Codigo, z.Nombre)).ToDictionaryAsync(z => z.Id, ct);
        var fecha = DateTimeOffset.UtcNow;
        var responsable = Nombre(yo);
        foreach (var lectura in lote)
        {
            if (!pedidos.TryGetValue(lectura.PedidoId, out var p)) return Results.NotFound();
            if (p.EmbalajeJson == null || EstadoEmbalaje(p) is not { } e || e.Version != lectura.Version
                || p.Estado is not (EstadoPedido.Controlado or EstadoPedido.Despachado))
                return Conflicto("cambio", $"Actualizá el pedido #{p.Numero} y revisá su embalaje.");
            var codigos = new HashSet<string>();
            Salida? salida = null;
            if (accion is "salida" or "anular")
            {
                foreach (var valor in lectura.Codigos)
                {
                    var codigo = valor?.Trim().ToUpperInvariant();
                    if (accion == "salida" && (codigo == p.Numero.ToString() || codigo == "#"+p.Numero))
                    {
                        if (lectura.Codigos.Length != 1) return Invalido("codigo", "Escaneá el pedido o sus bultos por separado.");
                        codigos.UnionWith(e.Bultos.Select(b => b.Codigo).Except(e.Salidas.Keys));
                    }
                    else if (codigo == null || !e.Bultos.Any(b => b.Codigo == codigo) || !codigos.Add(codigo)
                        || e.Salidas.ContainsKey(codigo) != (accion == "anular"))
                        return Conflicto("bulto", $"Bulto incorrecto o ya procesado en #{p.Numero}.");
                }
                if (codigos.Count == 0) return Conflicto("bulto", "No hay bultos para esta operación.");
            }
            switch (accion)
            {
                case "zona":
                    if (p.Estado != EstadoPedido.Controlado || p.Cancelado || !zonas.TryGetValue(solicitud.ZonaId ?? Guid.Empty, out var zona))
                        return Conflicto("zona", "Elegí una zona activa para los bultos pendientes.");
                    e.Zona = zona;
                    break;
                case "incidencia":
                    if (e.IncidenciaSalida != null) return Conflicto("incidencia", "Ya hay una incidencia abierta.");
                    e.IncidenciaSalida = motivo;
                    break;
                case "resolver":
                    if (e.IncidenciaSalida == null) return Conflicto("incidencia", "No hay incidencia abierta.");
                    e.IncidenciaSalida = null;
                    break;
                case "anular":
                    foreach (var codigo in codigos) e.Salidas.Remove(codigo);
                    (p.Estado, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Controlado, null, null);
                    break;
                case "salida":
                    if (p.Estado != EstadoPedido.Controlado || p.Cancelado || p.SalioSinRegistrar || e.Pausado
                        || e.IncidenciaSalida != null || e.Incidencias.Count > 0 || p.ControladoEn == null)
                        return Conflicto("estado", $"El pedido #{p.Numero} no está habilitado para salir.");
                    if (e.Zona != null && !zonas.ContainsKey(e.Zona.Id)) return Conflicto("zona", "Actualizá la zona de despacho.");
                    var avance = await Preparacion.Avance(db, p, ct);
                    if (!Preparacion.Completo(p, avance) || avance.Values.Any(a => a.Sobra > 0)
                        || e.Bultos.Any(b => b.Contenido.Count == 0 || b.Contenido.Any(c => c.Value <= 0 || !avance.ContainsKey(c.Key)))
                        || p.Lineas.Any(l => l.Controlado != avance[l.Id].Retirado || l.Controlado != e.Bultos.Sum(b => b.Contenido.GetValueOrDefault(l.Id))))
                        return Conflicto("control", $"Revisá las cantidades controladas del pedido #{p.Numero}.");
                    salida = new(transporte!, seguimiento, responsable, fecha, e.Zona);
                    foreach (var codigo in codigos) e.Salidas.Add(codigo, salida);
                    if (e.Salidas.Count == e.Bultos.Count)
                        (p.Estado, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Despachado, fecha, responsable);
                    break;
            }
            var evento = new EventoSalida(accion, codigos.ToArray(), responsable, fecha, motivo, e.Zona, salida);
            e.HistorialSalida.Add(evento);
            e.Version++;
            p.EmbalajeJson = JsonSerializer.Serialize(e, Json);
            AuditarPicking(db, yo, p, "Despacho · " + accion, evento);
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return lote.Length == 1 ? Results.Ok(await Detalle(db, pedidos[ids[0]], yo, ct)) : Results.Ok(new { pedidos = ids });
    }
}
