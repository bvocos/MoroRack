using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public static partial class StockEndpoints
{
    public sealed record NuevaRecepcion(string Origen, string Referencia, Guid UbicacionId);
    public sealed record PasoRecepcion(string Accion, int Version, Guid IdLectura, Guid? ArticuloId = null,
        string? Codigo = null, decimal Cantidad = 0, Guid? DestinoId = null, string? Nota = null, bool AceptarExceso = false);

    private static Task<decimal> EnRecepcion(AppDbContext db, Guid lugar, Guid articulo, CancellationToken ct) =>
        db.Recepciones.Where(r => r.UbicacionId == lugar && r.Estado != "Cerrada")
            .SelectMany(r => r.Lineas).Where(l => l.ArticuloId == articulo)
            .SumAsync(l => l.Recibida - l.Danada - l.Almacenada, ct);

    private static IQueryable<Ubicacion> LugaresEntrada(AppDbContext db, TipoZona tipo) =>
        db.Ubicaciones.Where(u => u.Activa && db.Zonas.Any(z => z.Id == u.ZonaId && z.Activa && z.Tipo == tipo));

    private static async Task<IResult> Recepciones(AppDbContext db, CancellationToken ct)
    {
        var zonas = await LugaresEntrada(db, TipoZona.Recepcion).Select(u => new { u.Id, u.Codigo }).ToListAsync(ct);
        var cuarentena = await LugaresEntrada(db, TipoZona.Cuarentena).Select(u => new { u.Id, u.Codigo }).ToListAsync(ct);
        var lista = await db.Recepciones.OrderBy(r => r.Estado == "Cerrada").ThenByDescending(r => r.Actualizada)
            .Select(r => new { r.Id, r.Origen, r.Referencia, r.Estado, r.Responsable, r.Actualizada }).ToListAsync(ct);
        return Results.Ok(new { zonas, cuarentena, lista });
    }

    private static async Task<IResult> VerRecepcion(Guid id, AppDbContext db, CancellationToken ct)
    {
        var r = await db.Recepciones.AsNoTracking().Include(x => x.Lineas).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Results.NotFound();
        var ids = r.Lineas.Select(l => l.ArticuloId).ToArray();
        var productos = await db.Articulos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var zona = await db.Ubicaciones.Where(u => u.Id == r.UbicacionId).Select(u => u.Codigo).SingleAsync(ct);
        var historial = await db.RegistrosAuditoria.Where(a => a.Entidad == "Recepcion" && a.EntidadId == id.ToString())
            .OrderByDescending(a => a.Id).Select(a => new { a.FechaHora, a.Usuario, a.Descripcion }).ToListAsync(ct);
        return Results.Ok(new { r.Id, r.Origen, r.Referencia, r.Estado, r.Version, zona, historial,
            lineas = r.Lineas.Select(l => new { articulo = Datos(productos[l.ArticuloId]), l.Esperada, l.Recibida,
                l.Controlada, l.Danada, l.Almacenada }) });
    }

    private static void AuditarEntrada(AppDbContext db, ClaimsPrincipal persona, Recepcion r, string descripcion, object datos)
    {
        r.Version++;
        r.Actualizada = DateTimeOffset.UtcNow;
        r.Responsable = persona.FindFirstValue("usuario") ?? "";
        db.RegistrosAuditoria.Add(new RegistroAuditoria {
            FechaHora = r.Actualizada, UsuarioId = persona.IdUsuario(), Usuario = r.Responsable,
            Accion = "Recepción", Entidad = "Recepcion", EntidadId = r.Id.ToString(),
            Descripcion = descripcion, DetalleJson = JsonSerializer.Serialize(datos, Json)
        });
    }

    private static async Task<IResult> CrearRecepcion(NuevaRecepcion p, ClaimsPrincipal persona, AppDbContext db, CancellationToken ct)
    {
        var referencia = p.Referencia?.Trim().ToUpperInvariant();
        if (p.Origen is not ("Dux" or "Manual") || string.IsNullOrEmpty(referencia) || referencia.Length > 100)
            return Invalido("referencia", "Indicá una referencia o identificador de comprobante de hasta 100 caracteres.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        if (!await LugaresEntrada(db, TipoZona.Recepcion).AnyAsync(u => u.Id == p.UbicacionId, ct))
            return Invalido("zona", "Elegí una zona de recepción activa.");
        if (await db.Recepciones.AnyAsync(r => r.Origen == p.Origen && r.Referencia == referencia, ct))
            return Conflicto("duplicada", "La referencia ya existe. Abrí la recepción registrada.");
        var r = new Recepcion { Origen = p.Origen, Referencia = referencia, UbicacionId = p.UbicacionId };
        db.Recepciones.Add(r);
        AuditarEntrada(db, persona, r, "Apertura · " + referencia, p);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await VerRecepcion(r.Id, db, ct);
    }

    private static async Task<IResult> OperarRecepcion(Guid id, PasoRecepcion p, ClaimsPrincipal persona, AppDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        var r = await db.Recepciones.Include(x => x.Lineas).SingleOrDefaultAsync(x => x.Id == id, ct);
        if (r == null) return Results.NotFound();
        if (r.Version != p.Version || r.Estado == "Cerrada" || (r.Estado == "Pausada") != (p.Accion == "continuar"))
            return Conflicto("estado", "La recepción cambió o no admite esta operación. Actualizala.");
        if (p.IdLectura == Guid.Empty || await db.Movimientos.AnyAsync(m => m.IdLectura == p.IdLectura, ct))
            return Conflicto("lectura", "Lectura inválida o ya procesada.");
        var nota = p.Nota?.Trim();
        if (nota?.Length > 200) return Invalido("nota", "Usá hasta 200 caracteres.");
        var descripcion = p.Accion;
        switch (p.Accion)
        {
            case "pausar": r.Estado = "Pausada"; break;
            case "continuar": r.Estado = "Abierta"; break;
            case "incidencia":
                if (string.IsNullOrEmpty(nota)) return Invalido("nota", "Describí la incidencia.");
                break;
            case "cerrar":
                if (r.Lineas.Count == 0 || r.Lineas.Any(l => l.Controlada != l.Recibida || l.Almacenada + l.Danada != l.Controlada))
                    return Conflicto("pendiente", "Completá el control y el almacenamiento antes de cerrar.");
                if (r.Lineas.Any(l => l.Recibida != l.Esperada || l.Danada > 0) && string.IsNullOrEmpty(nota))
                    return Invalido("nota", "Documentá las diferencias o daños antes de cerrar.");
                r.Estado = "Cerrada";
                break;
            case "esperar":
            case "recibir":
            case "controlar":
            case "daño":
            case "guardar":
                if (ErrorCantidad(p.Cantidad) is { } error) return Invalido("cantidad", error);
                var codigo = p.Codigo?.Trim();
                if (string.IsNullOrEmpty(codigo) || codigo.Length > 100) return Invalido("codigo", "Escaneá el producto.");
                var a = (await PorCodigo(db, codigo, ct)).SingleOrDefault(x => x.Id == p.ArticuloId);
                if (a == null || a.NoSeGuarda) return Conflicto("variante", "El código no corresponde a una variante almacenable.");
                var l = r.Lineas.SingleOrDefault(x => x.ArticuloId == a.Id);
                if (l == null && p.Accion is "esperar" or "recibir")
                {
                    l = new LineaRecepcion { ArticuloId = a.Id };
                    r.Lineas.Add(l);
                }
                if (l == null) return Conflicto("producto", "Producto no recibido.");
                var n = p.Cantidad;
                descripcion += $" · {a.Codigo} {a.Talle} {a.Color} × {n:0.###}";
                if (p.Accion == "esperar")
                {
                    if (l.Esperada > 0 || l.Recibida > 0) return Conflicto("duplicada", "La línea ya está registrada.");
                    l.Esperada = n;
                    break;
                }
                if (!await LugaresEntrada(db, TipoZona.Recepcion).AnyAsync(u => u.Id == r.UbicacionId, ct))
                    return Conflicto("zona", "Revisá la zona de recepción.");
                if (p.Accion == "recibir")
                {
                    if (l.Recibida + n > l.Esperada)
                    {
                        if (!p.AceptarExceso || string.IsNullOrEmpty(nota))
                            return Conflicto("exceso", "Confirmá y documentá el excedente o producto no previsto.");
                        descripcion += " · Excedente";
                    }
                    l.Recibida += n;
                }
                else if (p.Accion == "guardar")
                {
                    if (n > l.Controlada - l.Danada - l.Almacenada)
                        return Conflicto("saldo", "Supera lo controlado pendiente de almacenar.");
                    var destino = (await Fichas(db, [p.DestinoId ?? Guid.Empty], ct)).Values.SingleOrDefault();
                    if (destino == null || !destino.Activa || (destino.Tipo == "contenedor" && destino.EstanteriaId == null)
                        || await LugaresEntrada(db, TipoZona.Recepcion).AnyAsync(u => u.Id == destino.Id, ct)
                        || await LugaresEntrada(db, TipoZona.Cuarentena).AnyAsync(u => u.Id == destino.Id, ct))
                        return Invalido("destino", "Elegí un destino de almacenamiento activo.");
                    l.Almacenada += n;
                    descripcion += " → " + destino.Codigo;
                }
                else
                {
                    if (n > l.Recibida - l.Controlada) return Conflicto("cantidad", "Supera lo pendiente de control.");
                    l.Controlada += n;
                    if (p.Accion == "controlar") break;
                    if (string.IsNullOrEmpty(nota) || !await LugaresEntrada(db, TipoZona.Cuarentena).AnyAsync(u => u.Id == p.DestinoId, ct))
                        return Invalido("daño", "Indicá el daño y la zona de cuarentena.");
                    l.Danada += n;
                }
                var entrada = p.Accion == "recibir";
                var resultado = await Registrar(db, persona, a, n, entrada ? null : r.UbicacionId,
                    entrada ? r.UbicacionId : p.DestinoId, entrada ? MotivoMovimiento.Guardar : MotivoMovimiento.Mover,
                    "Recepción " + r.Referencia, null, p.IdLectura, ct, recepcionId: r.Id);
                if (resultado.Error != null) return resultado.Error;
                break;
            default: return Invalido("accion", "Operación desconocida.");
        }
        AuditarEntrada(db, persona, r, descripcion + (string.IsNullOrEmpty(nota) ? "" : " · " + nota), p);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await VerRecepcion(id, db, ct);
    }
}
