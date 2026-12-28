using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Api.Features.Pedidos;
using Api.Features.Productos;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public sealed record ConteoEnUbicacion(Guid UbicacionId, [property: JsonRequired] decimal Cantidad);

/// <param name="Revision">El último movimiento del artículo cuando se abrió el conteo: si cambió, hay que volver a mirar.</param>
/// <param name="Completo">«Esto es todo lo que hay»: sin esta confirmación no se registra nada.</param>
public sealed record PedidoContarTodo(Guid ArticuloId, [property: JsonRequired] long Revision, Guid IdLectura, List<ConteoEnUbicacion> Ubicaciones,
    decimal? Local, bool Completo);

/// <summary>Una ubicación del conteo: lo que tenía MoroRack y lo contado.</summary>
public sealed record UbicacionContada(Guid UbicacionId, string Codigo, decimal Esperado, decimal Contado);

/// <summary>
/// «Contar todo» un producto: lo que Dux espera, lo ubicado y lo contado por ubicación (y en el local, si está marcado Local).
/// Si el saldo de un estante no coincide, se corrige con un movimiento «Ajuste», sin editar los anteriores. Cada ubicación
/// queda también como un conteo físico (los de la carga progresiva). La diferencia con Dux queda como ajuste pendiente, que
/// aprueba un Administrador.
/// </summary>
public static partial class StockEndpoints
{
    public const string AccionContarTodo = "Contar todo";

    private static void MapearContarTodo(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/contar-todo/{id:guid}", VerContarTodo).RequerirPermiso("stock.mover");
        grupo.MapPost("/contar-todo", ContarTodo).RequerirPermiso("stock.mover");
    }

    private static async Task<IResult> VerContarTodo(Guid id, AppDbContext db, CancellationToken ct)
    {
        var articulo = await db.Articulos.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (articulo is null) return Results.NotFound();
        var saldos = (await Saldos.Calcular(db, articulo: id, ct: ct)).Where(s => s.Cantidad != 0).ToList();
        var fichas = await Fichas(db, saldos.Select(s => s.UbicacionId), ct);
        var existencia = await Existencias.De(db, articulo, ct);
        return Results.Ok(new
        {
            articulo = Datos(articulo, null),
            revision = await Revision(db, id, ct),
            stockDux = articulo.Stock,
            pendiente = existencia.Pendiente,
            esperado = existencia.Esperado,
            ubicado = existencia.Ubicado,
            enLocal = articulo.EnLocal,
            ubicaciones = saldos.Select(s => new { id = s.UbicacionId, codigo = fichas.GetValueOrDefault(s.UbicacionId)?.Codigo ?? "?", cantidad = s.Cantidad })
                .OrderBy(u => u.codigo, StringComparer.Ordinal),
        });
    }

    private static async Task<IResult> ContarTodo(PedidoContarTodo p, AppDbContext db, DuxCliente dux, TokenDux tokens, ClaimsPrincipal persona,
        ILoggerFactory registro, CancellationToken ct)
    {
        if (!p.Completo)
            return Conflicto("incompleto", "Un conteo incompleto no genera ajuste: confirmá «esto es todo lo que hay» para registrarlo.");
        if (p.IdLectura == Guid.Empty) return Invalido("idLectura", "Falta la identificación del conteo.");
        var ubicaciones = p.Ubicaciones ?? [];
        if (ubicaciones.GroupBy(u => u.UbicacionId).Any(g => g.Count() > 1)) return Invalido("ubicaciones", "Hay una ubicación repetida.");
        foreach (var c in ubicaciones.Select(u => u.Cantidad).Append(p.Local ?? 0))
            if (c < 0 || (c != 0 && ErrorCantidad(c) is not null)) return Invalido("cantidad", "Las cantidades van de cero en adelante, hasta tres decimales.");
        if (await db.ConteosTotales.AsNoTracking().SingleOrDefaultAsync(c => c.IdLectura == p.IdLectura, ct) is { } repetido)
            return Results.Ok(await ResultadoConteo(db, repetido, [], ct));

        var articulo = await db.Articulos.AsNoTracking().SingleOrDefaultAsync(a => a.Id == p.ArticuloId, ct);
        if (articulo is null) return Results.NotFound();
        if (articulo.NoSeGuarda) return Conflicto("noSeGuarda", $"{articulo.Visible()} no se guarda en el depósito: no se cuenta.");
        if (articulo.EnLocal && p.Local is null) return Invalido("local", "Está marcado «en el local»: contá también cuántos hay en el local.");
        if (!articulo.EnLocal && p.Local is not null) return Invalido("local", "No está marcado «en el local».");

        // Dux, leído en este momento (fuera del cerrojo: puede tardar). Sin stock informado por Dux, no se calcula la diferencia.
        decimal? stockDux = null;
        string? sinDux = null;
        var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
        if (tokens.Obtener(conexion) is not { } token || conexion?.IdDeposito is not { } deposito) sinDux = "Dux no está conectado o no tiene depósito elegido.";
        else
            try { stockDux = await dux.StockDe(token, articulo.Codigo, articulo.IdDetalle, deposito, ct); }
            catch (DuxException ex)
            {
                registro.CreateLogger("ContarTodo").LogWarning("No se pudo leer el stock de Dux al contar: {Motivo}", ex.Message);
                sinDux = $"No se pudo leer el stock de Dux: {ex.Message}";
            }
        if (stockDux is null) sinDux ??= "Dux no informa stock de este producto en el depósito.";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Cerrar(db, ct);
        if (await db.ConteosTotales.AsNoTracking().SingleOrDefaultAsync(c => c.IdLectura == p.IdLectura, ct) is { } yaEsta)
            return Results.Ok(await ResultadoConteo(db, yaEsta, [], ct));
        if (p.Revision != await Revision(db, p.ArticuloId, ct)) return StockCambio();

        var saldos = (await Saldos.Calcular(db, articulo: p.ArticuloId, ct: ct)).ToDictionary(s => s.UbicacionId, s => s.Cantidad);
        var faltan = saldos.Where(s => s.Value != 0 && ubicaciones.All(u => u.UbicacionId != s.Key)).Select(s => s.Key).ToList();
        var fichas = await Fichas(db, saldos.Keys.Concat(ubicaciones.Select(u => u.UbicacionId)), ct);
        if (faltan.Count > 0)
            return Conflicto("faltanUbicaciones", $"Falta contar {string.Join(", ", faltan.Select(f => fichas.GetValueOrDefault(f)?.Codigo ?? "?"))}: si no hay nada, poné 0.");
        foreach (var u in ubicaciones)
            if (fichas.GetValueOrDefault(u.UbicacionId) is not { Activa: true })
                return Conflicto("inactiva", "Una de las ubicaciones ya no existe en el plano.");

        // Ajuste interno: cada estante que no coincide se corrige con un movimiento «Ajuste».
        var detalle = new List<UbicacionContada>();
        foreach (var u in ubicaciones.OrderBy(u => fichas[u.UbicacionId].Codigo, StringComparer.Ordinal))
        {
            var antes = saldos.GetValueOrDefault(u.UbicacionId);
            detalle.Add(new(u.UbicacionId, fichas[u.UbicacionId].Codigo, antes, u.Cantidad));
            if (antes == u.Cantidad) continue;
            var sobra = u.Cantidad > antes;
            var r = await Registrar(db, persona, articulo, Math.Abs(u.Cantidad - antes), sobra ? null : u.UbicacionId, sobra ? u.UbicacionId : null,
                MotivoMovimiento.Ajuste, $"Contar todo: había {antes:0.###}, se contaron {u.Cantidad:0.###}", null, null, ct);
            if (r.Error is not null) return r.Error;
        }
        var revision = await Revision(db, p.ArticuloId, ct);
        var ahora = DateTimeOffset.UtcNow;
        var usuario = persona.FindFirstValue("usuario") ?? "";
        // Cada ubicación también queda como conteo físico (el de la carga progresiva), vigente hasta el próximo movimiento.
        foreach (var d in detalle)
            db.RegistrosAuditoria.Add(new RegistroAuditoria
            {
                Accion = AccionConteo, Entidad = "Articulo", EntidadId = p.ArticuloId.ToString(), UsuarioId = persona.IdUsuario(), Usuario = usuario, FechaHora = ahora,
                Descripcion = $"{articulo.Visible()} · {d.Codigo} · {d.Contado}",
                DetalleJson = JsonSerializer.Serialize(new Conteo(p.ArticuloId, d.UbicacionId, d.Contado, revision, Guid.NewGuid()), Json),
            });

        var pendiente = (await Comparacion.Pendiente(db, ct)).GetValueOrDefault(p.ArticuloId);
        var deposito2 = detalle.Sum(d => d.Contado);
        decimal? diferencia = stockDux is { } s ? deposito2 + (p.Local ?? 0) - (s + pendiente) : null;
        var conteo = new ConteoTotal
        {
            ArticuloId = p.ArticuloId, FechaHora = ahora, UsuarioId = persona.IdUsuario(), Usuario = usuario, IdLectura = p.IdLectura,
            ContadoDeposito = deposito2, ContadoLocal = p.Local, StockDux = stockDux, Pendiente = pendiente, Diferencia = diferencia,
            DetalleJson = JsonSerializer.Serialize(detalle, Json),
        };
        db.ConteosTotales.Add(conteo);
        // Un conteo nuevo reemplaza lo que esperaba aprobación de ese producto.
        foreach (var viejo in await db.AjustesDux.Where(a => a.ArticuloId == p.ArticuloId && (a.Estado == EstadoAjusteDux.Pendiente || a.Estado == EstadoAjusteDux.ContarDeNuevo)).ToListAsync(ct))
        {
            viejo.Estado = EstadoAjusteDux.Descartado;
            viejo.Motivo = "Lo reemplazó un conteo más nuevo.";
        }
        AjusteDux? ajuste = null;
        if (diferencia is { } dif && dif != 0)
        {
            ajuste = new AjusteDux
            {
                ConteoId = conteo.Id, ArticuloId = p.ArticuloId, CodItem = articulo.Codigo, IdDetItem = articulo.IdDetalle, Diferencia = dif,
                Estado = EstadoAjusteDux.Pendiente, CreadoEn = ahora, CreadoPor = usuario,
            };
            ajuste.CodExterno = AjustesDux.CodigoExterno(ajuste.Id);
            db.AjustesDux.Add(ajuste);
        }
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            Accion = AccionContarTodo, Entidad = "Articulo", EntidadId = p.ArticuloId.ToString(), UsuarioId = persona.IdUsuario(), Usuario = usuario, FechaHora = ahora,
            Descripcion = $"{articulo.Visible()}: depósito {deposito2:0.###}{(p.Local is { } l ? $", local {l:0.###}" : "")}, " +
                          (stockDux is { } sd ? $"Dux {sd:0.###} + pendiente {pendiente:0.###}, diferencia {diferencia:+0.###;-0.###;0}" : "sin stock de Dux"),
            DetalleJson = JsonSerializer.Serialize(new { conteo.Id, conteo.ContadoDeposito, conteo.ContadoLocal, conteo.StockDux, conteo.Pendiente, conteo.Diferencia, ubicaciones = detalle, ajuste = ajuste?.Id }, Json),
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await ResultadoConteo(db, conteo, detalle, ct, sinDux));
    }

    private static async Task<object> ResultadoConteo(AppDbContext db, ConteoTotal c, List<UbicacionContada> detalle, CancellationToken ct, string? sinDux = null)
    {
        if (detalle.Count == 0) detalle = JsonSerializer.Deserialize<List<UbicacionContada>>(c.DetalleJson, Json) ?? [];
        var ajuste = await db.AjustesDux.AsNoTracking().Where(a => a.ConteoId == c.Id).Select(a => new { a.Id, a.Diferencia, estado = a.Estado.ToString() }).SingleOrDefaultAsync(ct);
        return new
        {
            id = c.Id, contadoDeposito = c.ContadoDeposito, contadoLocal = c.ContadoLocal, stockDux = c.StockDux, pendiente = c.Pendiente, diferencia = c.Diferencia,
            ajustados = detalle.Where(d => d.Esperado != d.Contado).Select(d => new { d.Codigo, antes = d.Esperado, ahora = d.Contado }),
            ajuste, sinDux = c.StockDux is null ? sinDux ?? "Dux no informó stock: no se calculó la diferencia." : null,
        };
    }
}
