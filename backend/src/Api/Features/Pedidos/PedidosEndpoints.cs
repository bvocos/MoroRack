using System.Security.Claims;
using System.Text.Json;
using Api.Features.Stock;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record PedidoEleccion(Guid? ArticuloId, bool NoSeArma = false);
public sealed record PedidoRetiro(Guid UbicacionId, string? Codigo, decimal Cantidad, Guid? IdLectura, Guid? LineaId=null, bool Manual=false);
public sealed record PedidoDevolucion(Guid LineaId, Guid UbicacionId, decimal Cantidad, Guid? IdLectura);

/// <summary>
/// Los pedidos para preparar: la lista por estado, el detalle con dónde está cada producto, armar (retirar del estante con
/// la pistola), controlar (volver a escanear) y despachar.
/// </summary>
public static partial class PedidosEndpoints
{
    /// <summary>Quien tiene tomado un pedido lo pierde si pasa este rato sin escanear nada: otro lo puede tomar.</summary>
    public static readonly TimeSpan TomadoSinActividad = TimeSpan.FromMinutes(20);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var g = rutas.MapGroup("/api/pedidos").WithTags("Pedidos");
        g.MapGet("/plantas", Api.Features.Deposito.PlantasEndpoints.Listar).RequerirPermiso("pedidos.ver");
        g.MapGet("/", Listar).RequerirPermiso("pedidos.ver");
        g.MapGet("/{id:guid}", Ver).RequerirPermiso("pedidos.ver");
        g.MapPut("/{id:guid}/lineas/{linea:guid}/articulo", Elegir).RequerirPermiso("pedidos.emparejar");
        g.MapPost("/{id:guid}/tomar", Tomar).RequerirPermiso("pedidos.armar");
        g.MapPost("/lote", Asignar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/faltante", Faltante).RequerirPermiso("pedidos.armar");
        g.MapGet("/operarios", Operarios).RequerirPermiso("pedidos.emparejar");
        g.MapPost("/{id:guid}/soltar", Soltar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/retiros", Retirar).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/devoluciones", Devolver).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/lineas/{linea:guid}/local", DelLocal).RequerirPermiso("pedidos.armar");
        g.MapPost("/{id:guid}/controles", Controlar).RequerirPermiso("pedidos.controlar");
        g.MapGet("/zonas-despacho", ZonasDespacho).RequerirPermiso("pedidos.despachar");
        g.MapPost("/despachar", DespacharLote).RequerirPermiso("pedidos.despachar");
        g.MapPost("/{id:guid}/despachar", Despachar).RequerirPermiso("pedidos.despachar");
        g.MapPost("/{id:guid}/cerrar", CerrarSinPreparar).RequerirPermiso("pedidos.emparejar");
        g.MapPost("/{id:guid}/cerrar-sin-descontar", CerrarSinDescontar).RequerirPermiso("pedidos.cerrarsindescontar");
        g.MapPost("/actualizar", ActualizarAhora).RequerirPermiso("pedidos.armar");
        g.MapGet("/comparacion", Comparacion.Ver).RequerirPermiso("stock.ver");
        g.MapPost("/comparacion/{id:guid}/revision", Comparacion.Revisar).RequerirPermiso("stock.mover");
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
    private static async Task<IResult> Listar(EstadoPedido? estado, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var semana = DateTimeOffset.UtcNow.AddDays(-7);
        var pedidos = await db.Pedidos.AsNoTracking().Include(p => p.Lineas)
            .Where(p => p.Estado != EstadoPedido.Despachado || p.DespachadoEn > semana || p.SalioSinRegistrar).ToListAsync(ct);
        var todas = pedidos.SelectMany(p => p.Lineas).Select(l => l.Id).ToList();
        var retirado = await Preparacion.Retirado(db, pedidos.SelectMany(p => p.Lineas).ToList(), ct);
        var articulos = await Preparacion.Articulos(db, pedidos.SelectMany(p => p.Lineas), ct);
        // Las líneas que tuvieron algún movimiento (aunque después se haya devuelto): para «nada para preparar».
        var conMovimientos = (await db.Movimientos.AsNoTracking().Where(m => m.LineaPedidoId != null && todas.Contains(m.LineaPedidoId.Value))
            .Select(m => m.LineaPedidoId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
        var filas = pedidos.Select(p =>
        {
            var avance = p.Lineas.ToDictionary(l => l.Id, l => new AvanceLinea(Preparacion.Requerido(p, l, articulos), retirado.GetValueOrDefault(l.Id)));
            return new
            {
                p.Id, p.Numero, p.Comprador, p.PagadoEn, p.CreadoEnTienda, p.Retiro, p.FormaEntrega, p.Estado, p.Cancelado, p.SalioSinRegistrar, p.ArmandoPor,
                p.EnvioTienda, p.EnvioTiendaDesde, estadoDesde = EstadoDesde(p),
                despacho = ResumenDespacho(p),
                hayQueDevolver = Preparacion.HayQueDevolver(avance),
                nadaParaPreparar = p.Estado is EstadoPedido.PorPreparar or EstadoPedido.Armando && !p.Cancelado && !p.SalioSinRegistrar
                    && Preparacion.Completo(p, avance) && p.Lineas.All(l => !conMovimientos.Contains(l.Id)),
                productos = p.Lineas.Where(l => l.Vigente).Sum(l => l.Cantidad),
                porResolver = p.Lineas.Count(l => l.Vigente && l.Estado is EstadoLinea.SinEmparejar or EstadoLinea.Kit),
            };
        }).Where(f => !f.Cancelado || f.hayQueDevolver).ToList();
        return Results.Ok(new
        {
            cuantos = Enum.GetValues<EstadoPedido>().ToDictionary(e => e.ToString(), e => filas.Count(f => f.Estado == e)),
            pedidos = filas.Where(f => estado is null || f.Estado == estado).OrderBy(f => f.PagadoEn ?? f.CreadoEnTienda),
            // Para decir por qué no hay pedidos: sin conectar, sin activar, con error o al día.
            tiendaNube = await ConexionTiendaNubeEndpoints.EstadoLectura(db, yo.IsInRole(Perfiles.Administrador), ct),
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
        var saldos = (await Saldos.Calcular(db,articulos:ids.ToArray(),ct:ct)).Where(s=>s.Cantidad>0).ToList();
        var reservas=await Reservar(db,saldos,ct);
        var fichas = await StockEndpoints.Fichas(db, saldos.Select(s => s.UbicacionId), ct);
        var muebles=fichas.Values.Select(f=>f.EstanteriaId).OfType<Guid>().ToArray();
        var zonas=fichas.Values.Select(f=>f.ZonaId).OfType<Guid>().ToArray();
        var puntos=await db.Estanterias.Where(e=>muebles.Contains(e.Id)).Select(e=>new {e.Id,e.X,e.Y})
            .Concat(db.Zonas.Where(z=>zonas.Contains(z.Id)).Select(z=>new {z.Id,z.X,z.Y}))
            .ToDictionaryAsync(e=>e.Id,ct);
        var inicio=await db.RegistrosAuditoria.Where(r=>r.Entidad=="Pedido" && r.EntidadId==p.Id.ToString() && r.Accion==Asignacion)
            .MaxAsync(r=>(DateTimeOffset?)r.FechaHora,ct);
        var incidencias=(await db.RegistrosAuditoria.Where(r=>r.Entidad=="Pedido" && r.EntidadId==p.Id.ToString() && r.Accion=="Faltante de picking")
            .OrderByDescending(r=>r.Id).Select(r=>r.DetalleJson).ToListAsync(ct))
            .Select(j=>JsonSerializer.Deserialize<Incidencia>(j,Json)!).DistinctBy(i=>i.LineaId).ToDictionary(i=>i.LineaId);
        // Lo del local: «Local: 4 (según Dux)», y lo que ya salió de ahí para este pedido («Sale del local», en Local.cs).
        var locales = await Existencias.De(db, articulos.Values.Where(a => a.EnLocal), ct);
        var tomado = p.ArmandoPorId is not null && p.ArmandoDesde > DateTimeOffset.UtcNow - TomadoSinActividad;
        return new
        {
            p.Id, p.Numero, p.Comprador, p.CreadoEnTienda, p.PagadoEn, p.Retiro, p.FormaEntrega, p.TraidoPor, p.Estado, p.Cancelado, p.SalioSinRegistrar,
            p.EstadoTienda, p.PagoTienda, p.EnvioTienda, p.EnvioTiendaDesde, estadoDesde = EstadoDesde(p),
            armandoPor = tomado ? p.ArmandoPor : null, tomadoPorMi = tomado && p.ArmandoPorId == yo.IdUsuario(),
            inicioPicking=inicio, ultimaActividad=p.ArmandoDesde,
            p.ArmadoPor, p.ArmadoEn, armadoPorMi = p.ArmadoPorId == yo.IdUsuario(), p.ControladoPor, p.ControladoEn, p.ControloQuienArmo, p.DespachadoPor, p.DespachadoEn,
            embalaje = EstadoEmbalaje(p)?.Vista(), despacho = ResumenDespacho(p),
            hayQueDevolver = Preparacion.HayQueDevolver(avance),
            completo = Preparacion.Completo(p, avance),
            nadaParaPreparar = await Preparacion.NadaParaPreparar(db, p, avance, ct),
            lineas = p.Lineas.OrderByDescending(l => l.Vigente).ThenBy(l => l.Sku).ThenBy(l => l.Nombre).Select(l =>
            {
                var a = l.ArticuloId is { } x ? articulos.GetValueOrDefault(x) : null;
                var av = avance[l.Id];
                return new
                {
                    l.Id, l.Sku, l.Nombre, l.Variante, l.Cantidad, l.Vigente, l.Estado, l.Como, l.Motivo, l.Controlado, l.IdVariante, l.DelLocal,
                    av.Requerido, av.Retirado, av.Falta, av.Sobra,
                    faltante=av.Falta>0 ? incidencias.GetValueOrDefault(l.Id)?.Nota : null,
                    articulo = a is null ? null : StockEndpoints.Datos(a),
                    local = a is null ? null : locales.GetValueOrDefault(a.Id)?.DatosLocal(),
                    ubicaciones = a is null ? [] : saldos.Where(s => s.ArticuloId == a.Id).Select(s => {
                        var ubicacion=fichas[s.UbicacionId];
                        var punto=puntos.GetValueOrDefault(ubicacion.EstanteriaId ?? ubicacion.ZonaId ?? Guid.Empty);
                        return new { ubicacion, s.Cantidad, x=punto?.X, y=punto?.Y,
                            reservado=reservas.De(l.Id,s.UbicacionId), disponible=reservas.Disponible(l.Id,a.Id,s.UbicacionId) };
                    })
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
            if (l.IdVariante is { } variante) await RecordarVariante(db, variante, art.Id, Nombre(yo), l.Id, ct);
        }
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            FechaHora = DateTimeOffset.UtcNow, UsuarioId = yo.IdUsuario(), Usuario = Nombre(yo), Accion = e.NoSeArma ? "No se arma" : "Emparejar",
            Entidad = "LineaPedido", EntidadId = l.Id.ToString(), Descripcion = $"Pedido {p.Numero}: {l.Sku ?? l.Nombre}{(l.Variante is null ? "" : $" ({l.Variante})")}",
            DetalleJson = JsonSerializer.Serialize(new { l.IdVariante, articulo = articulo?.Codigo, articulo?.Talle, articulo?.Color }, Json),
        });
        // Si era lo único que faltaba, el pedido queda armado (con quien hizo los retiros).
        if (e.NoSeArma) await Preparacion.Destrabar(db, [p], yo.IdUsuario(), Nombre(yo), "No sale del depósito", ct);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }

    /// <summary>
    /// Recuerda el artículo de una variante de Tienda Nube y lo aplica a los otros pedidos sin terminar con esa variante que
    /// no tienen nada retirado (ni elegido a mano ni «no sale del depósito»). Devuelve cuántas líneas cambió.
    /// </summary>
    public static async Task<int> RecordarVariante(AppDbContext db, long variante, Guid articuloId, string quien, Guid? salvoLinea, CancellationToken ct)
    {
        var anterior = await db.EleccionesVariante.SingleOrDefaultAsync(x => x.IdVariante == variante, ct);
        if (anterior is null) db.EleccionesVariante.Add(anterior = new EleccionVariante { IdVariante = variante });
        (anterior.ArticuloId, anterior.Usuario, anterior.FechaHora) = (articuloId, quien, DateTimeOffset.UtcNow);
        var otras = await db.LineasPedido.Where(o => o.IdVariante == variante && o.Id != salvoLinea && o.Estado != EstadoLinea.NoSeArma && o.Como != ComoSeEmparejo.Elegido)
            .Join(db.Pedidos.Where(x => x.Estado == EstadoPedido.PorPreparar || x.Estado == EstadoPedido.Armando), o => o.PedidoId, x => x.Id, (o, x) => o).ToListAsync(ct);
        var conRetiro = (await Preparacion.Retirado(db, otras, ct)).Where(r => r.Value != 0).Select(r => r.Key).ToHashSet();
        var cambian = otras.Where(o => !conRetiro.Contains(o.Id)).ToList();
        foreach (var o in cambian) (o.Estado, o.ArticuloId, o.Como, o.Motivo) = (EstadoLinea.Emparejada, articuloId, ComoSeEmparejo.Elegido, null);
        return cambian.Count;
    }

    // ——— Armar ———

    /// <summary>Usa la misma asignación transaccional que el lote.</summary>
    private static async Task<IResult> Tomar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var resultado=await Asignar(new Lote([id],null),yo,db,ct);
        if(resultado is not IStatusCodeHttpResult {StatusCode:200}) return resultado;
        return Results.Ok(await Detalle(db,(await Buscar(db,id,ct))!,yo,ct));
    }

    /// <summary>Lo deja para que lo arme otro. Quien lo tiene, o alguien que puede emparejar (el encargado).</summary>
    private static async Task<IResult> Soltar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db,ct);
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (p.ArmandoPorId is null) return Results.Ok(await Detalle(db, p, yo, ct));
        if (p.ArmandoPorId != yo.IdUsuario() && !yo.HasClaim(Autorizacion.ClaimPermiso, "pedidos.emparejar"))
            return Conflicto("tomado", $"Lo está armando {p.ArmandoPor}: lo puede soltar esa persona o el encargado.");
        (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
        if (p.Estado == EstadoPedido.Armando) p.Estado = EstadoPedido.PorPreparar;
        AuditarPicking(db,yo,p,"Liberación de picking",new {p.Numero});
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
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
            if (anterior.DesdeId != r.UbicacionId || anterior.Cantidad != r.Cantidad || anterior.LineaPedidoId is null ||
                (r.LineaId.HasValue && r.LineaId!=anterior.LineaPedidoId) ||
                !await db.LineasPedido.AnyAsync(l=>l.Id==anterior.LineaPedidoId && l.PedidoId==id,ct) ||
                !(await ArticulosDelCodigo(db,codigo,ct)).Contains(anterior.ArticuloId))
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
        if(candidatos.Count>1 && !(r.Manual && r.LineaId.HasValue))
            return Conflicto("variante","Código compartido. Escaneá la variante exacta o confirmá la línea manualmente.");
        var saldos=await Saldos.Calcular(db,articulos:candidatos.ToArray(),ct:ct);
        var reservas=await Reservar(db,saldos,ct);
        var linea = p.Lineas.Where(l => (!r.LineaId.HasValue || l.Id==r.LineaId) && l.Estado == EstadoLinea.Emparejada && l.ArticuloId is { } a && candidatos.Contains(a) && avance[l.Id].Falta > 0)
            .OrderByDescending(l=>reservas.De(l.Id,r.UbicacionId)).ThenBy(l=>l.Id).FirstOrDefault();
        if (linea is null)
        {
            var esDelPedido = p.Lineas.Any(l => l.ArticuloId is { } a && candidatos.Contains(a) && avance[l.Id].Requerido > 0);
            return Conflicto("noCoincide", esDelPedido ? $"De «{codigo}» ya se retiró todo lo del pedido." : $"«{codigo}» no es de este pedido: no lo saques.");
        }
        if (r.Cantidad > avance[linea.Id].Falta)
            return Conflicto("deMas", $"Del pedido falta sacar {avance[linea.Id].Falta:0.###} de {linea.Sku}, no {r.Cantidad:0.###}.");
        var articulo = await db.Articulos.SingleAsync(a => a.Id == linea.ArticuloId, ct);
        if(!p.SalioSinRegistrar && reservas.Disponible(linea.Id,articulo.Id,r.UbicacionId)<r.Cantidad &&
            saldos.Any(s=>s.UbicacionId==r.UbicacionId && s.ArticuloId==articulo.Id && s.Cantidad>=r.Cantidad))
            return Conflicto("reservado","Estas unidades están reservadas para otra línea. Revisá las ubicaciones disponibles.");
        if(r.Manual) AuditarPicking(db,yo,p,"Retiro manual",new {linea.Id,r.UbicacionId,r.Cantidad,articulo.Codigo});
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
            if (p.SalioSinRegistrar) Preparacion.YaSalio(p, Nombre(yo), DateTimeOffset.UtcNow);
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
        await Preparacion.Destrabar(db, [p], yo.IdUsuario(), Nombre(yo), "Devolución de lo que sobraba", ct);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { repetido = false, movimiento = resultado.Respuesta, pedido = await Detalle(db, p, yo, ct) });
    }

    // El control de bultos está en Embalaje.cs.

    /// <summary>
    /// «Nada para preparar» (no hay nada que sacar del estante y nunca se sacó nada, como un pedido que sólo tiene el envío):
    /// una persona lo cierra. Queda despachado por ella y en la auditoría.
    /// </summary>
    /// <summary>
    /// Desde cuándo está en su estado. Los pedidos de antes de guardarlo se estiman con las fechas de cada paso.
    /// </summary>
    internal static DateTimeOffset EstadoDesde(Pedido p) => p.EstadoDesde ?? p.Estado switch
    {
        EstadoPedido.Despachado => p.DespachadoEn,
        EstadoPedido.Controlado => p.ControladoEn,
        EstadoPedido.Armado => p.ArmadoEn,
        _ => null,
    } ?? p.IngresoEn;

    public sealed record MotivoCierre(string? Motivo);

    /// <summary>
    /// Salió en Tienda Nube y no se va a registrar de dónde (por ejemplo, salió del local sin la marca, o de otro depósito):
    /// el encargado lo cierra sin descontar nada, con el motivo. Queda en la auditoría con lo que faltaba.
    /// </summary>
    private static async Task<IResult> CerrarSinDescontar(Guid id, MotivoCierre m, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        if (m.Motivo?.Trim() is not { Length: >= 3 and <= 300 } motivo) return Invalido("motivo", "Escribí el motivo (de 3 a 300 caracteres).");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (!p.SalioSinRegistrar) return Conflicto("estado", "Este pedido no tiene nada por registrar.");
        var avance = await Preparacion.Avance(db, p, ct);
        var faltaban = p.Lineas.Where(l => avance[l.Id].Falta > 0).Select(l => new { l.Sku, falta = avance[l.Id].Falta }).ToList();
        (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
        Preparacion.YaSalio(p, Nombre(yo), DateTimeOffset.UtcNow);
        AuditarPicking(db, yo, p, "Cerrado sin descontar", new { p.Numero, motivo, faltaban });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }

    /// <summary>
    /// «Actualizar ahora»: revisa Tienda Nube enseguida. Si la última revisión fue hace menos de 30 segundos, no vuelve a
    /// consultar (el límite de consultas de Tienda Nube es para toda la tienda).
    /// </summary>
    private static async Task<IResult> ActualizarAhora(ServicioTiendaNube servicio, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        var r = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        var reciente = r?.UltimaRevisionEn is { } u && DateTimeOffset.UtcNow - u < ServicioTiendaNube.MinimoEntreRevisiones;
        if (!reciente)
        {
            try { await servicio.Ciclo(forzarRevision: true, ct); }
            catch (TiendaNube.TiendaNubeException) { }
        }
        return Results.Ok(new { tiendaNube = await ConexionTiendaNubeEndpoints.EstadoLectura(db, yo.IsInRole(Perfiles.Administrador), ct), revisado = !reciente });
    }

    private static async Task<IResult> CerrarSinPreparar(Guid id, ClaimsPrincipal yo, AppDbContext db, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await Buscar(db, id, ct) is not { } p) return Results.NotFound();
        if (!await Preparacion.NadaParaPreparar(db, p, await Preparacion.Avance(db, p, ct), ct))
            return Conflicto("estado", "Este pedido tiene algo para preparar: se arma y se controla como siempre.");
        (p.ArmandoPorId, p.ArmandoPor, p.ArmandoDesde) = (null, null, null);
        (p.Estado, p.DespachadoEn, p.DespachadoPor) = (EstadoPedido.Despachado, DateTimeOffset.UtcNow, Nombre(yo));
        AuditarPicking(db, yo, p, "Cerrado sin preparar", new { p.Numero, motivo = "Nada para sacar del depósito" });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(await Detalle(db, p, yo, ct));
    }
}
