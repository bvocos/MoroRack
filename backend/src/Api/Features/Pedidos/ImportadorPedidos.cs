using Api.Features.Pedidos.TiendaNube;
using Api.Features.Stock;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public enum ResultadoImportacion { Nuevo, Actualizado, SinCambios, Ignorado }

/// <summary>
/// Aplica lo que dice Tienda Nube de un pedido. Lo que llegue (webhook repetido, fuera de orden, la revisión de cada 5 minutos)
/// es siempre el estado leído de la API en ese momento: aplicarlo dos veces da lo mismo.
/// </summary>
public sealed class ImportadorPedidos(AppDbContext db, ILogger<ImportadorPedidos> log)
{
    /// <summary>Empareja varias líneas de una vez: los artículos por código (sin distinguir mayúsculas) y lo elegido por variante.</summary>
    public static async Task<Dictionary<LineaLeida, Emparejamiento>> Emparejar(AppDbContext db, IReadOnlyCollection<LineaLeida> lineas, CancellationToken ct)
    {
        var codigos = lineas.Where(l => l.Sku is not null).Select(l => l.Sku!.ToLowerInvariant()).Distinct().ToList();
        var variantes = lineas.Where(l => l.IdVariante is not null).Select(l => l.IdVariante!.Value).Distinct().ToList();
        var articulos = await db.Articulos.AsNoTracking().Where(a => codigos.Contains(a.Codigo.ToLower())).ToListAsync(ct);
        var elegidos = await db.EleccionesVariante.AsNoTracking().Where(e => variantes.Contains(e.IdVariante)).ToDictionaryAsync(e => e.IdVariante, e => e.ArticuloId, ct);
        return lineas.Distinct().ToDictionary(l => l, l =>
        {
            // El código exacto primero; si no hay, el mismo sin distinguir mayúsculas.
            var exactos = articulos.Where(a => a.Codigo == l.Sku).ToList();
            var candidatos = exactos.Count > 0 ? exactos : articulos.Where(a => string.Equals(a.Codigo, l.Sku, StringComparison.OrdinalIgnoreCase)).ToList();
            return Emparejador.Emparejar(l, candidatos, l.IdVariante is { } v && elegidos.TryGetValue(v, out var e) ? e : null);
        });
    }

    /// <param name="cargaInicial">La primera lectura: lo que Tienda Nube ya tiene embalado o despachado no entra.</param>
    /// <param name="cargaInicialEn">Cuándo se hizo la primera lectura: lo pagado antes y embalado después ya había salido.</param>
    /// <param name="traidoPor">El administrador que lo trajo a mano por número: entra aunque Tienda Nube ya lo tenga embalado.</param>
    public async Task<ResultadoImportacion> Aplicar(PedidoLeido leido, bool cargaInicial, DateTimeOffset? cargaInicialEn, CancellationToken ct,
        string? traidoPor = null)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        // El mismo cerrojo que los movimientos: mientras se cambia el pedido, nadie retira por él.
        await StockEndpoints.Cerrar(db, ct);
        var pedido = await db.Pedidos.Include(p => p.Lineas).SingleOrDefaultAsync(p => p.IdTiendaNube == leido.Id, ct);
        ResultadoImportacion resultado;
        if (pedido is null)
        {
            if (!leido.Pagado || leido.Anulado) return ResultadoImportacion.Ignorado;
            var salio = false;
            if (traidoPor is not null) salio = leido.DespachadoEnTienda;
            else if (leido.EmbaladoEnTienda)
            {
                // Ya estaba embalado o despachado antes de que MoroRack leyera pedidos: no es trabajo pendiente.
                if (cargaInicial || cargaInicialEn is { } desde && (leido.PagadoEn ?? leido.CreadoEn) < desde) return ResultadoImportacion.Ignorado;
                salio = true;
            }
            pedido = new Pedido { IdTiendaNube = leido.Id, IngresoEn = DateTimeOffset.UtcNow, Estado = EstadoPedido.PorPreparar, SalioSinRegistrar = salio, TraidoPor = traidoPor };
            db.Pedidos.Add(pedido);
            Copiar(leido, pedido);
            var emparejadas = await Emparejar(db, leido.Lineas, ct);
            foreach (var l in leido.Lineas) pedido.Lineas.Add(NuevaLinea(l, emparejadas[l]));
            if (salio) log.LogWarning("El pedido {Numero} llegó embalado o despachado sin retiro registrado en MoroRack.", leido.Numero);
            resultado = ResultadoImportacion.Nuevo;
        }
        else
        {
            // Una lectura más vieja que la guardada (un aviso que llegó tarde): no se vuelve atrás.
            if (leido.ModificadoEn < pedido.ModificadoEnTienda) return ResultadoImportacion.SinCambios;
            pedido.TraidoPor ??= traidoPor;
            Copiar(leido, pedido);
            await ActualizarLineas(pedido, leido, ct);
            resultado = ResultadoImportacion.Actualizado;
        }

        await Recalcular(pedido, leido, ct);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return resultado;
    }

    private static void Copiar(PedidoLeido leido, Pedido pedido)
    {
        pedido.Numero = leido.Numero;
        pedido.Comprador = leido.Comprador;
        pedido.CreadoEnTienda = leido.CreadoEn;
        pedido.PagadoEn = leido.PagadoEn;
        pedido.ModificadoEnTienda = leido.ModificadoEn;
        pedido.EstadoTienda = leido.Estado;
        pedido.PagoTienda = leido.Pago;
        pedido.EnvioTienda = leido.Envio;
        pedido.Retiro = leido.Retiro;
        pedido.FormaEntrega = leido.Entrega.Nombre;
        pedido.Cancelado = leido.Anulado;
    }

    private static LineaPedido NuevaLinea(LineaLeida l, Emparejamiento e) => Copiar(l, new LineaPedido { IdTiendaNube = l.Id }, e);

    private static LineaPedido Copiar(LineaLeida l, LineaPedido linea, Emparejamiento? e)
    {
        linea.IdProducto = l.IdProducto;
        linea.IdVariante = l.IdVariante;
        linea.Sku = l.Sku;
        linea.Nombre = l.Nombre;
        linea.Variante = l.Valores.Count > 0 ? string.Join(" / ", l.Valores) : null;
        linea.Cantidad = l.Cantidad;
        linea.Vigente = true;
        if (e is not null)
        {
            linea.Estado = e.Estado;
            linea.ArticuloId = e.ArticuloId;
            linea.Como = e.Como;
            linea.Motivo = e.Motivo;
        }
        return linea;
    }

    /// <summary>
    /// Las líneas nuevas entran; las que cambiaron de producto se vuelven a emparejar (también las que no se habían podido
    /// emparejar: puede que Dux ya tenga el artículo); las que ya no están quedan fuera. Lo elegido a mano no se pisa.
    /// </summary>
    private async Task ActualizarLineas(Pedido pedido, PedidoLeido leido, CancellationToken ct)
    {
        var porId = pedido.Lineas.ToDictionary(l => l.IdTiendaNube);
        var reemparejar = leido.Lineas.Where(l => !porId.TryGetValue(l.Id, out var actual) || actual.Estado == EstadoLinea.SinEmparejar ||
            actual.Estado != EstadoLinea.NoSeArma && actual.Como != ComoSeEmparejo.Elegido && (actual.Sku != l.Sku || actual.IdVariante != l.IdVariante)).ToList();
        var emparejadas = await Emparejar(db, reemparejar, ct);
        foreach (var l in leido.Lineas)
        {
            if (porId.TryGetValue(l.Id, out var actual)) Copiar(l, actual, emparejadas.GetValueOrDefault(l));
            else pedido.Lineas.Add(NuevaLinea(l, emparejadas[l]));
        }
        var vigentes = leido.Lineas.Select(l => l.Id).ToHashSet();
        foreach (var l in pedido.Lineas.Where(l => !vigentes.Contains(l.IdTiendaNube))) l.Vigente = false;
    }

    /// <summary>
    /// El estado de MoroRack según lo retirado y lo que dice Tienda Nube:
    /// - Si ahora falta sacar algo de un pedido armado o controlado (cambió en Tienda Nube), vuelve a «por preparar».
    /// - Si Tienda Nube lo embaló o despachó y acá falta retirar algo, queda «salió sin registrar»: no se descuenta solo.
    /// - Si Tienda Nube lo despachó y acá estaba armado o controlado, queda despachado.
    /// </summary>
    private async Task Recalcular(Pedido pedido, PedidoLeido leido, CancellationToken ct)
    {
        // Las líneas nuevas todavía no tienen movimientos: no hace falta que estén guardadas para calcular.
        var avance = await Preparacion.Avance(db, pedido, ct);
        var completo = Preparacion.Completo(pedido, avance);
        // Una salida física parcial conserva los bultos incluso si cambia el pedido comercial.
        if (PedidosEndpoints.TieneSalidas(pedido)) return;
        if (!completo && pedido.Estado is EstadoPedido.Armado or EstadoPedido.Controlado)
        {
            pedido.Estado = EstadoPedido.PorPreparar;
            (pedido.ArmadoPorId, pedido.ArmadoPor, pedido.ArmadoEn) = (null, null, null);
            (pedido.ControladoPorId, pedido.ControladoPor, pedido.ControladoEn, pedido.ControloQuienArmo) = (null, null, null, false);
            foreach (var l in pedido.Lineas) l.Controlado = 0;
            pedido.EmbalajeJson = null;
        }
        if (pedido.Cancelado) return;
        // Lo trajo a mano el administrador aunque estuviera embalado: «embalado» no basta, sí «despachado».
        var embalado = pedido.TraidoPor is null ? leido.EmbaladoEnTienda : leido.DespachadoEnTienda;
        if (embalado && !completo && pedido.Estado is EstadoPedido.PorPreparar or EstadoPedido.Armando)
        {
            if (!pedido.SalioSinRegistrar) log.LogWarning("El pedido {Numero} se embaló en Tienda Nube sin retiro registrado en MoroRack.", pedido.Numero);
            pedido.SalioSinRegistrar = true;
        }
        // Un cambio en Tienda Nube (sacaron un producto, cambió la cantidad) puede dejar sin nada por sacar un pedido a medio
        // armar: pasa a Armado con quien hizo los retiros. También si en la misma lectura llegó embalado o despachado: así
        // después puede quedar despachado, en vez de quedar armando para siempre.
        if (completo) await Preparacion.Destrabar(db, [pedido], null, "Tienda Nube", "Cambió en Tienda Nube", ct);
        if (pedido.EmbalajeJson == null && leido.DespachadoEnTienda && completo && pedido.Estado is EstadoPedido.Armado or EstadoPedido.Controlado)
        {
            pedido.Estado = EstadoPedido.Despachado;
            pedido.DespachadoEn = DateTimeOffset.UtcNow;
            pedido.DespachadoPor = "Tienda Nube";
        }
    }
}
