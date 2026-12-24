using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record PedidoEleccion(Guid? ArticuloId, bool NoSeArma = false);
public sealed record PedidoRetiro(Guid UbicacionId, string? Codigo, decimal Cantidad, Guid? IdLectura);
public sealed record PedidoDevolucion(Guid LineaId, Guid UbicacionId, decimal Cantidad, Guid? IdLectura);
public sealed record PedidoControl(string? Codigo);

/// <summary>
/// Los pedidos para preparar: la lista por estado, el detalle con dónde está cada producto, armar (retirar del estante con
/// la pistola), controlar (volver a escanear) y despachar.
/// </summary>
public static class PedidosEndpoints
{
    /// <summary>Quien tiene tomado un pedido lo pierde si pasa este rato sin escanear nada: otro lo puede tomar.</summary>
    public static readonly TimeSpan TomadoSinActividad = TimeSpan.FromMinutes(20);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var g = rutas.MapGroup("/api/pedidos").WithTags("Pedidos");
        g.MapGet("/", Listar).RequerirPermiso("pedidos.ver");
        g.MapGet("/{id:guid}", Ver).RequerirPermiso("pedidos.ver");
        g.MapPut("/{id:guid}/lineas/{linea:guid}/articulo", Elegir).RequerirPermiso("pedidos.emparejar");
        g.MapPost("/{id:guid}/tomar", Tomar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/soltar", Soltar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/retiros", Retirar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/devoluciones", Devolver).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/controles", Controlar).RequerirPermiso("pedidos.controlar");
        g.MapPost("/{id:guid}/despachar", Despachar).RequerirPermiso("pedidos.despachar");
        g.MapGet("/comparacion", Comparacion.Ver).RequerirPermiso("stock.ver");
    }

    private static IResult Conflicto(string motivo, string titulo, object? detalle = null) => StockEndpoints.Conflicto(motivo, titulo, detalle);
    private static IResult Invalido(string campo, string mensaje) => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });
    private static string Nombre(ClaimsPrincipal p) => p.FindFirstValue("usuario") ?? "";

    private static Task<Pedido?> Buscar(AppDbContext db, Guid id, CancellationToken ct) => db.Pedidos.Include(p => p.Lineas).SingleOrDefaultAsync(p => p.Id == id, ct);

    private static bool TomadoPorOtro(Pedido p, ClaimsPrincipal yo) =>
        p.ArmandoPorId is { } quien && quien != yo.IdUsuario() && p.ArmandoDesde > DateTimeOffset.UtcNow - TomadoSinActividad;

    // ——— Lista y detalle ———

    /// <summary>
    /// Por estado, del más viejo al más nuevo (por fecha de pago). Los anulados sin nada retirado no se muestran; los
    /// despachados, los de la última semana.
    /// </summary>
    private static async Task<IResult> Listar(EstadoPedido? estado, AppDbContext db, CancellationToken ct)
    {
        var semana = DateTimeOffset.UtcNow.AddDays(-7);
        var pedidos = await db.Pedidos.AsNoTracking().Include(p => p.Lineas)
            .Where(p => p.Estado != EstadoPedido.Despachado || p.DespachadoEn > semana || p.SalioSinRegistrar).ToListAsync(ct);
        var retirado = await Preparacion.Retirado(db, pedidos.SelectMany(p => p.Lineas).Select(l => l.Id).ToList(), ct);
        var articulos = await Preparacion.Articulos(db, pedidos.SelectMany(p => p.Lineas), ct);
        var filas = pedidos.Select(p =>
        {
            var avance = p.Lineas.ToDictionary(l => l.Id, l => new AvanceLinea(Preparacion.Requerido(p, l, articulos), retirado.GetValueOrDefault(l.Id)));
            return new
            {
                p.Id, p.Numero, p.Comprador, p.PagadoEn, p.CreadoEnTienda, p.Retiro, p.Estado, p.Cancelado, p.SalioSinRegistrar, p.ArmandoPor,
                hayQueDevolver = Preparacion.HayQueDevolver(avance),
                productos = p.Lineas.Where(l => l.Vigente).Sum(l => l.Cantidad),
                porResolver = p.Lineas.Count(l => l.Vigente && l.Estado is EstadoLinea.SinEmparejar or EstadoLinea.Kit),
            };
        }).Where(f => !f.Cancelado || f.hayQueDevolver).ToList();
        return Results.Ok(new
        {
            cuantos = Enum.GetValues<EstadoPedido>().ToDictionary(e => e.ToString(), e => filas.Count(f => f.Estado == e)),
            pedidos = filas.Where(f => estado is null || f.Estado == estado).OrderBy(f => f.PagadoEn ?? f.CreadoEnTienda),
        });
    }

    private static async Task<IResult> Ver(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct) =>
        await Buscar(db, id, ct) is { } p ? Results.Ok(await Detalle(db, p, yo, ct)) : Results.NotFound();

    /// <summary>Cada producto con sus ubicaciones con saldo, ordenadas por código (el orden del recorrido), y el stock de Dux.</summary>
    internal static async Task<object> Detalle(AppDbContext db, Pedido p, ClaimsPrincipal yo, CancellationToken ct)
    {
        var avance = await Preparacion.Avance(db, p, ct);
        var articulos = await Preparacion.Articulos(db, p.Lineas, ct);
        var ids = articulos.Keys.ToList();
        var saldos = new List<Saldo>();
        foreach (var a in ids) saldos.AddRange((await Saldos.Calcular(db, articulo: a, ct: ct)).Where(s => s.Cantidad > 0));
        var fichas = await StockEndpoints.Fichas(db, saldos.Select(s => s.UbicacionId), ct);
        // Lo del local: «Local: 4 (según Dux)». Retirarlo del local al armar queda para después (ver docs/plan.md).
        var locales = await Existencias.De(db, articulos.Values.Where(a => a.EnLocal), ct);
        var tomado = p.ArmandoPorId is not null && p.ArmandoDesde > DateTimeOffset.UtcNow - TomadoSinActividad;
        return new
        {
            p.Id, p.Numero, p.Comprador, p.CreadoEnTienda, p.PagadoEn, p.Retiro, p.Estado, p.Cancelado, p.SalioSinRegistrar,
            p.EstadoTienda, p.PagoTienda, p.EnvioTienda,
            armandoPor = tomado ? p.ArmandoPor : null, tomadoPorMi = tomado && p.ArmandoPorId == yo.IdUsuario(),
            p.ArmadoPor, p.ArmadoEn, armadoPorMi = p.ArmadoPorId == yo.IdUsuario(), p.ControladoPor, p.ControladoEn, p.ControloQuienArmo, p.DespachadoPor, p.DespachadoEn,
            hayQueDevolver = Preparacion.HayQueDevolver(avance),
            completo = Preparacion.Completo(p, avance),
            lineas = p.Lineas.OrderByDescending(l => l.Vigente).ThenBy(l => l.Sku).ThenBy(l => l.Nombre).Select(l =>
            {
                var a = l.ArticuloId is { } x ? articulos.GetValueOrDefault(x) : null;
                var av = avance[l.Id];
                return new
                {
                    l.Id, l.Sku, l.Nombre, l.Variante, l.Cantidad, l.Vigente, l.Estado, l.Como, l.Motivo, l.Controlado, l.IdVariante,
                    av.Requerido, av.Retirado, av.Falta, av.Sobra,
                    articulo = a is null ? null : StockEndpoints.Datos(a),
                    local = a is null ? null : locales.GetValueOrDefault(a.Id)?.DatosLocal(),
                    ubicaciones = a is null ? [] : saldos.Where(s => s.ArticuloId == a.Id).Select(s => new { ubicacion = fichas[s.UbicacionId], s.Cantidad })
                        .OrderBy(u => u.ubicacion.Codigo, StringComparer.Ordinal).ToList(),
                };
            }),
        };
    }

    // ——— Emparejar a mano ———

    /// <summary>
    /// Elige el artículo de un producto sin emparejar o de un kit, o decide que no sale del depósito. Lo elegido se recuerda
    /// por el Id de la variante: se aplica a los otros pedidos abiertos con esa variante y a los que lleguen.
    /// </summary>
    private static async Task<IResult> Elegir(Guid id, Guid linea, PedidoEleccion e, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await Buscar(db, id, ct) is not { } p || p.Lineas.SingleOrDefault(l => l.Id == linea) is not { } l) return Results.NotFound();
        if ((await Preparacion.Avance(db, p, ct))[l.Id].Retirado != 0)
            return Conflicto("retirado", "De este producto ya se retiró mercadería: devolvela antes de cambiar el artículo.");
        Articulo? articulo = null;
        if (e.NoSeArma) (l.Estado, l.ArticuloId, l.Como, l.Motivo) = (EstadoLinea.NoSeArma, null, null, "Se decidió que no sale del depósito.");
        else
        {
            if (e.ArticuloId is not { } a || await db.Articulos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == a, ct) is not { } art)
                return Invalido("articuloId", "Elegí un artículo.");
            articulo = art;
            (l.Estado, l.ArticuloId, l.Como, l.Motivo) = (EstadoLinea.Emparejada, art.Id, ComoSeEmparejo.Elegido, null);
            if (l.IdVariante is { } variante)
            {
                var anterior = await db.EleccionesVariante.SingleOrDefaultAsync(x => x.IdVariante == variante, ct);
                if (anterior is null) db.EleccionesVariante.Add(anterior = new EleccionVariante { IdVariante = variante });
                (anterior.ArticuloId, anterior.Usuario, anterior.FechaHora) = (art.Id, Nombre(yo), DateTimeOffset.UtcNow);
                // Los otros pedidos sin terminar con la misma variante, si no tienen nada retirado.
                var otras = await db.LineasPedido.Where(o => o.IdVariante == variante && o.Id != l.Id && o.Estado != EstadoLinea.NoSeArma && o.Como != ComoSeEmparejo.Elegido)
                    .Join(db.Pedidos.Where(x => x.Estado == EstadoPedido.PorPreparar || x.Estado == EstadoPedido.Armando), o => o.PedidoId, x => x.Id, (o, x) => o).ToListAsync(ct);
                var conRetiro = (await Preparacion.Retirado(db, otras.Select(o => o.Id).ToList(), ct)).Where(r => r.Value != 0).Select(r => r.Key).ToHashSet();
                foreach (var o in otras.Where(o => !conRetiro.Contains(o.Id))) (o.Estado, o.ArticuloId, o.Como, o.Motivo) = (EstadoLinea.Emparejada, art.Id, ComoSeEmparejo.Elegido, null);
            }
        }
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            FechaHora = DateTimeOffset.UtcNow, UsuarioId = yo.IdUsuario(), Usuario = Nombre(yo), Accion = e.NoSeArma ? "No se arma" : "Emparejar",
            Entidad = "LineaPedido", EntidadId = l.Id.ToString(), Descripcion = $"Pedido {p.Numero}: {l.Sku ?? l.Nombre}{(l.Variante is null ? "" : $" ({l.Variante})")}",
            DetalleJson = JsonSerializer.Serialize(new { l.IdVariante, articulo = articulo?.Codigo, articulo?.Talle, articulo?.Color }, Json),
        });
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }

    // ——— Armar ———

    /// <summary>Lo toma para armarlo. Dos personas no arman el mismo pedido a la vez; la condición va en el mismo UPDATE.</summary>
    private static async Task<IResult> Tomar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var libre = ahora - TomadoSinActividad;
        var usuario = yo.IdUsuario();
        var nombre = Nombre(yo);
        var tomados = await db.Pedidos.Where(p => p.Id == id && !p.Cancelado && (p.Estado == EstadoPedido.PorPreparar || p.Estado == EstadoPedido.Armando) &&
                (p.ArmandoPorId == null || p.ArmandoPorId == usuario || p.ArmandoDesde < libre))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ArmandoPorId, usuario).SetProperty(p => p.ArmandoPor, nombre)
                .SetProperty(p => p.ArmandoDesde, ahora).SetProperty(p => p.Estado, EstadoPedido.Armando), ct);
        if (await Buscar(db, id, ct) is not { } pedido) return Results.NotFound();
        if (tomados == 0)
        {
            if (pedido.Cancelado) return Conflicto("cancelado", "El pedido se canceló en Tienda Nube.");
            if (pedido.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando)) return Conflicto("estado", "El pedido ya está armado.");
            return Conflicto("tomado", $"Lo está armando {pedido.ArmandoPor}.", new { pedido.ArmandoPor });
        }
        return Results.Ok(await Detalle(db, pedido, yo, ct));
    }

    /// <summary>Lo deja para que lo arme otro. Quien lo tiene, o alguien que puede emparejar (el encargado).</summary>
    private static async Task<IResult> Soltar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (p.ArmandoPorId is null) return Results.Ok(await Detalle(db, p, yo, ct));
        if (p.ArmandoPorId != yo.IdUsuario() && !yo.HasClaim(Autorizacion.ClaimPermiso, "pedidos.emparejar"))
            return Conflicto("tomado", $"Lo está armando {p.ArmandoPor}: lo puede soltar esa persona o el encargado.");
        (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
        if (p.Estado == EstadoPedido.Armando) p.Estado = EstadoPedido.PorPreparar;
        await db.SaveChangesAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }

    /// <summary>
    /// Ubicación y producto escaneados: registra el retiro como un movimiento de stock más, con el producto del pedido. Si
    /// el producto no es del pedido, o ya está todo, frena. Sirve también para decir de dónde salió un pedido que «salió sin
    /// registrar». Una lectura repetida (un corte de red) no se cuenta dos veces.
    /// </summary>
    private static async Task<IResult> Retirar(Guid id, PedidoRetiro r, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (r.Cantidad is <= 0 or > StockEndpoints.CantidadMaxima || decimal.Round(r.Cantidad, 3) != r.Cantidad)
            return Invalido("cantidad", "La cantidad tiene que ser mayor que cero, con hasta tres decimales.");
        var codigo = r.Codigo?.Trim() ?? "";
        if (codigo.Length is 0 or > 100) return Invalido("codigo", "Escaneá el producto.");
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (r.IdLectura is { } lectura && await db.Movimientos.AsNoTracking().SingleOrDefaultAsync(m => m.IdLectura == lectura, ct) is { } anterior)
        {
            if (anterior.DesdeId != r.UbicacionId || anterior.Cantidad != r.Cantidad || anterior.LineaPedidoId is null)
                return Conflicto("lecturaRepetida", "Esa lectura ya se registró con otro producto, cantidad o ubicación.");
            return await Buscar(db, id, ct) is { } yaHecho ? Results.Ok(new { repetido = true, pedido = await Detalle(db, yaHecho, yo, ct) }) : Results.NotFound();
        }
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (p.Cancelado) return Conflicto("cancelado", "El pedido se canceló en Tienda Nube: no se retira nada.");
        if (!p.SalioSinRegistrar)
        {
            if (p.Estado is not (EstadoPedido.PorPreparar or EstadoPedido.Armando)) return Conflicto("estado", "El pedido ya está armado.");
            if (p.ArmandoPorId != yo.IdUsuario() || p.ArmandoDesde <= DateTimeOffset.UtcNow - TomadoSinActividad)
                return TomadoPorOtro(p, yo) ? Conflicto("tomado", $"Lo está armando {p.ArmandoPor}.") : Conflicto("sinTomar", "Tomá el pedido para armarlo.");
        }

        var avance = await Preparacion.Avance(db, p, ct);
        var candidatos = await ArticulosDelCodigo(db, codigo, ct);
        var linea = p.Lineas.Where(l => l.Estado == EstadoLinea.Emparejada && l.ArticuloId is { } a && candidatos.Contains(a) && avance[l.Id].Falta > 0)
            .OrderBy(l => l.Sku).FirstOrDefault();
        if (linea is null)
        {
            var esDelPedido = p.Lineas.Any(l => l.ArticuloId is { } a && candidatos.Contains(a) && avance[l.Id].Requerido > 0);
            return Conflicto("noCoincide", esDelPedido ? $"De «{codigo}» ya se retiró todo lo del pedido." : $"«{codigo}» no es de este pedido: no lo saques.");
        }
        if (r.Cantidad > avance[linea.Id].Falta)
            return Conflicto("deMas", $"Del pedido falta sacar {avance[linea.Id].Falta:0.###} de {linea.Sku}, no {r.Cantidad:0.###}.");
        var articulo = await db.Articulos.SingleAsync(a => a.Id == linea.ArticuloId, ct);
        var resultado = await StockEndpoints.Registrar(db, yo, articulo, r.Cantidad, r.UbicacionId, null, MotivoMovimiento.Retirar,
            $"Pedido {p.Numero}", null, r.IdLectura, ct, linea.Id);
        if (resultado.Error is not null) return resultado.Error;

        avance = await Preparacion.Avance(db, p, ct);
        p.ArmandoDesde = DateTimeOffset.UtcNow;
        if (Preparacion.Completo(p, avance))
        {
            (p.ArmadoPorId, p.ArmadoPor, p.ArmadoEn) = (yo.IdUsuario(), Nombre(yo), DateTimeOffset.UtcNow);
            (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
            // Si había salido sin registrar, ya salió: queda despachado.
            if (p.SalioSinRegistrar) (p.Estado, p.SalioSinRegistrar, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Despachado, false, DateTimeOffset.UtcNow, Nombre(yo));
            else p.Estado = EstadoPedido.Armado;
        }
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { repetido = false, movimiento = resultado.Respuesta, pedido = await Detalle(db, p, yo, ct) });
    }

    /// <summary>Los artículos que corresponden a un código escaneado: por código de barras, o por el código de Dux.</summary>
    private static async Task<HashSet<Guid>> ArticulosDelCodigo(AppDbContext db, string codigo, CancellationToken ct)
    {
        var porBarras = await db.Articulos.AsNoTracking().Where(a => a.CodigosBarra.Contains(codigo)).Select(a => a.Id).ToListAsync(ct);
        if (porBarras.Count > 0) return porBarras.ToHashSet();
        return (await db.Articulos.AsNoTracking().Where(a => a.Codigo == codigo).Select(a => a.Id).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>Lo retirado de más (el pedido cambió o se anuló después de sacarlo) vuelve a una ubicación.</summary>
    private static async Task<IResult> Devolver(Guid id, PedidoDevolucion d, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (d.Cantidad is <= 0 or > StockEndpoints.CantidadMaxima || decimal.Round(d.Cantidad, 3) != d.Cantidad)
            return Invalido("cantidad", "La cantidad tiene que ser mayor que cero, con hasta tres decimales.");
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (d.IdLectura is { } lectura && await db.Movimientos.AsNoTracking().AnyAsync(m => m.IdLectura == lectura && m.LineaPedidoId == d.LineaId && m.HaciaId == d.UbicacionId, ct))
            return await Buscar(db, id, ct) is { } ya ? Results.Ok(new { repetido = true, pedido = await Detalle(db, ya, yo, ct) }) : Results.NotFound();
        if (await Buscar(db, id, ct) is not { } p || p.Lineas.SingleOrDefault(l => l.Id == d.LineaId) is not { ArticuloId: { } articuloId } linea) return Results.NotFound();
        var sobra = (await Preparacion.Avance(db, p, ct))[linea.Id].Sobra;
        if (d.Cantidad > sobra) return Conflicto("deMas", sobra == 0 ? "De este producto no hay nada para devolver." : $"Para devolver hay {sobra:0.###}, no {d.Cantidad:0.###}.");
        var articulo = await db.Articulos.SingleAsync(a => a.Id == articuloId, ct);
        // Vuelve a donde se elija, aunque ahí haya otros productos.
        var resultado = await StockEndpoints.Registrar(db, yo, articulo, d.Cantidad, null, d.UbicacionId, MotivoMovimiento.Guardar,
            $"Devuelto del pedido {p.Numero}", null, d.IdLectura, ct, linea.Id);
        if (resultado.Error is not null) return resultado.Error;
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { repetido = false, movimiento = resultado.Respuesta, pedido = await Detalle(db, p, yo, ct) });
    }

    // ——— Controlar y despachar ———

    /// <summary>
    /// Vuelve a escanear cada producto. No lo controla quien lo armó, salvo un administrador, y queda a la vista y en la
    /// auditoría. Si el producto no es del pedido o ya se contó todo, frena.
    /// </summary>
    private static async Task<IResult> Controlar(Guid id, PedidoControl c, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var codigo = c.Codigo?.Trim() ?? "";
        if (codigo.Length is 0 or > 100) return Invalido("codigo", "Escaneá el producto.");
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (p.Estado != EstadoPedido.Armado) return Conflicto("estado", p.Estado == EstadoPedido.Controlado ? "El pedido ya está controlado." : "El pedido todavía no está armado.");
        var esAdmin = yo.IsInRole(Perfiles.Administrador);
        if (p.ArmadoPorId == yo.IdUsuario() && !esAdmin) return Conflicto("quienArmo", "Lo armaste vos: lo tiene que controlar otra persona.");

        var avance = await Preparacion.Avance(db, p, ct);
        var candidatos = await ArticulosDelCodigo(db, codigo, ct);
        var linea = p.Lineas.Where(l => l.ArticuloId is { } a && candidatos.Contains(a) && l.Controlado < avance[l.Id].Requerido).OrderBy(l => l.Sku).FirstOrDefault();
        if (linea is null)
        {
            var esDelPedido = p.Lineas.Any(l => l.ArticuloId is { } a && candidatos.Contains(a) && avance[l.Id].Requerido > 0);
            return Conflicto("noCoincide", esDelPedido ? $"«{codigo}» ya se contó todo: sobra uno en el paquete." : $"«{codigo}» no es de este pedido: sacalo del paquete.");
        }
        linea.Controlado += Math.Min(1, avance[linea.Id].Requerido - linea.Controlado);
        if (p.Lineas.All(l => l.Controlado >= avance[l.Id].Requerido))
        {
            var mismo = p.ArmadoPorId == yo.IdUsuario();
            (p.Estado, p.ControladoPorId, p.ControladoPor, p.ControladoEn, p.ControloQuienArmo) = (EstadoPedido.Controlado, yo.IdUsuario(), Nombre(yo), DateTimeOffset.UtcNow, mismo);
            if (mismo)
                db.RegistrosAuditoria.Add(new RegistroAuditoria
                {
                    FechaHora = DateTimeOffset.UtcNow, UsuarioId = yo.IdUsuario(), Usuario = Nombre(yo), Accion = "Controló lo que armó",
                    Entidad = "Pedido", EntidadId = p.Id.ToString(), Descripcion = $"Pedido {p.Numero}", DetalleJson = "{}",
                });
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Conflicto("cambio", "El pedido cambió mientras escaneabas: volvé a escanear ese producto."); }
        await transaccion.CommitAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }

    private static async Task<IResult> Despachar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (p.Estado != EstadoPedido.Controlado) return Conflicto("estado", "Se despacha un pedido controlado.");
        (p.Estado, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Despachado, DateTimeOffset.UtcNow, Nombre(yo));
        await db.SaveChangesAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }
}
