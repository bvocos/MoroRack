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
    /// <param name="traidoPor">El administrador que lo trajo a mano por número: entra aunque Tienda Nube ya lo tenga embalado o despachado.</param>
    public async Task<ResultadoImportacion> Aplicar(PedidoLeido leido, bool cargaInicial, DateTimeOffset? cargaInicialEn, CancellationToken ct,
        string? traidoPor = null)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        // El mismo cerrojo que los movimientos: mientras se cambia el pedido, nadie retira por él.
        await StockEndpoints.Cerrar(db, ct);
        var pedido = await db.Pedidos.Include(p => p.Lineas).SingleOrDefaultAsync(p => p.IdTiendaNube == leido.Id, ct);
        ResultadoImportacion resultado;
        var igual = false;
        if (pedido is null)
        {
            if (!leido.Pagado || leido.Anulado) return ResultadoImportacion.Ignorado;
            // Ya estaba embalado o despachado antes de que MoroRack leyera pedidos: no es trabajo pendiente. Lo que llega
            // embalado después entra como cualquier otro (embalado no es despachado), y lo despachado lo resuelve Recalcular.
            if (traidoPor is null && leido.EmbaladoEnTienda &&
                (cargaInicial || cargaInicialEn is { } desde && (leido.PagadoEn ?? leido.CreadoEn) < desde)) return ResultadoImportacion.Ignorado;
            pedido = new Pedido { IdTiendaNube = leido.Id, IngresoEn = DateTimeOffset.UtcNow, Estado = EstadoPedido.PorPreparar, TraidoPor = traidoPor };
            db.Pedidos.Add(pedido);
            Copiar(leido, pedido);
            var emparejadas = await Emparejar(db, leido.Lineas, ct);
            foreach (var l in leido.Lineas) pedido.Lineas.Add(NuevaLinea(l, emparejadas[l]));
            resultado = ResultadoImportacion.Nuevo;
        }
        else
        {
            // Una lectura más vieja que la guardada (un aviso que llegó tarde): no se vuelve atrás.
            if (leido.ModificadoEn < pedido.ModificadoEnTienda) return ResultadoImportacion.SinCambios;
            // La revisión pide desde el último modificado menos un margen: ese pedido vuelve siempre. Se recalcula y se reempareja
            // igual (el stock o Dux pueden haber cambiado), pero si nada cambió no cuenta como actualizado.
            igual = leido.ModificadoEn == pedido.ModificadoEnTienda;
            pedido.TraidoPor ??= traidoPor;
            Copiar(leido, pedido);
            await ActualizarLineas(pedido, leido, ct);
            resultado = ResultadoImportacion.Actualizado;
        }

        await Recalcular(pedido, leido, ct);
        if (resultado == ResultadoImportacion.Actualizado && igual && !db.ChangeTracker.HasChanges()) resultado = ResultadoImportacion.SinCambios;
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
        // Cuándo cambió el envío en Tienda Nube: la fecha de modificación del pedido en la lectura que trajo el cambio.
        if (pedido.EnvioTiendaDesde is null || pedido.EnvioTienda != leido.Envio)
            pedido.EnvioTiendaDesde = leido.Envio is null or "unpacked" ? leido.PagadoEn ?? leido.CreadoEn : leido.ModificadoEn;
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
    /// - «Embalado» en Tienda Nube no es «salió»: sigue en su estado y se arma como siempre (lo marca la pantalla).
    /// - Si Tienda Nube lo despachó y acá falta retirar algo, pasa a despachado. Si ninguno de sus productos tiene stock
    ///   ubicado no hay nada que descontar y se cierra solo; si alguno tiene, queda «falta registrar de dónde salió». Nunca
    ///   se descuenta solo.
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
        // Trabado de antes: se había marcado al embalar, pero Tienda Nube todavía no lo despachó. Vuelve a armarse normalmente.
        if (pedido.SalioSinRegistrar && pedido.Estado is EstadoPedido.PorPreparar or EstadoPedido.Armando && !leido.DespachadoEnTienda)
        {
            pedido.SalioSinRegistrar = false;
            Auditar(pedido, "Destrabado: embalado no es despachado", new { envio = leido.Envio });
        }
        if (leido.DespachadoEnTienda && !completo && (pedido.Estado is EstadoPedido.PorPreparar or EstadoPedido.Armando
            || pedido.Estado == EstadoPedido.Despachado && pedido.SalioSinRegistrar))
        {
            await SalioEnTienda(pedido, avance, ct);
            return;
        }
        // Un cambio en Tienda Nube (sacaron un producto, cambió la cantidad) puede dejar sin nada por sacar un pedido a medio
        // armar: pasa a Armado con quien hizo los retiros. También si en la misma lectura llegó embalado o despachado: así
        // después puede quedar despachado, en vez de quedar armando para siempre.
        if (completo) await Preparacion.Destrabar(db, [pedido], null, "Tienda Nube", "Cambió en Tienda Nube", ct);
        if (pedido.EmbalajeJson == null && leido.DespachadoEnTienda && completo && pedido.Estado is EstadoPedido.Armado or EstadoPedido.Controlado)
        {
            pedido.Estado = EstadoPedido.Despachado;
            pedido.DespachadoEn = DateTimeOffset.UtcNow;
            pedido.DespachadoPor = Sistema;
        }
    }

    public const string Sistema = "Tienda Nube";
    public const string FaltaRegistrar = "Despachado en Tienda Nube: falta registrar de dónde salió";
    public const string CerradoSolo = "Despachado en Tienda Nube sin stock ubicado: se cerró solo";

    /// <summary>
    /// Tienda Nube lo despachó y acá falta retirar algo: queda despachado. Si ninguno de los productos que faltan tiene stock
    /// ubicado, no hay nada que descontar y se cierra solo; si alguno tiene, queda «falta registrar de dónde salió» hasta que
    /// alguien registre la ubicación o el local, o el encargado lo cierre sin descontar. Nunca se descuenta solo.
    /// </summary>
    private async Task SalioEnTienda(Pedido pedido, IReadOnlyDictionary<Guid, AvanceLinea> avance, CancellationToken ct)
    {
        var faltan = pedido.Lineas.Where(l => l.Vigente && avance[l.Id].Falta > 0 && l.ArticuloId is not null).Select(l => l.ArticuloId!.Value).ToList();
        // Una línea sin emparejar se busca por su código: si ningún artículo de Dux con ese código tiene stock ubicado, no hay
        // nada que descontar. Sin SKU no se sabe qué producto es: la decide una persona, no se cierra a ciegas.
        var sinEmparejar = pedido.Lineas.Where(l => l.Vigente && avance[l.Id].Falta > 0 && l.ArticuloId is null).ToList();
        var sinSku = sinEmparejar.Any(l => string.IsNullOrWhiteSpace(l.Sku));
        var codigos = sinEmparejar.Select(l => l.Sku?.Trim() ?? "").Where(s => s.Length > 0).Distinct().ToList();
        if (codigos.Count > 0) faltan.AddRange(await db.Articulos.AsNoTracking().Where(a => codigos.Contains(a.Codigo)).Select(a => a.Id).ToListAsync(ct));
        var revisar = faltan.Distinct().ToArray();
        var conStock = sinSku || revisar.Length > 0 && (await Saldos.Calcular(db, articulos: revisar, ct: ct)).Any(s => s.Cantidad > 0);
        var antes = pedido.SalioSinRegistrar;
        (pedido.ArmandoPorId, pedido.ArmandoPor, pedido.ArmandoDesde) = (null, null, null);
        if (pedido.Estado != EstadoPedido.Despachado)
            (pedido.Estado, pedido.DespachadoEn, pedido.DespachadoPor) = (EstadoPedido.Despachado, DateTimeOffset.UtcNow, Sistema);
        pedido.SalioSinRegistrar = conStock;
        var productos = pedido.Lineas.Where(l => l.Vigente && avance[l.Id].Falta > 0).Select(l => l.Sku).ToList();
        if (conStock && !antes)
        {
            log.LogWarning("El pedido {Numero} se despachó en Tienda Nube sin retiro registrado en MoroRack.", pedido.Numero);
            Auditar(pedido, FaltaRegistrar, new { productos });
        }
        else if (!conStock) Auditar(pedido, CerradoSolo, new { productos });
    }

    private void Auditar(Pedido p, string accion, object detalle) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria
        {
            FechaHora = DateTimeOffset.UtcNow, Usuario = Sistema, Accion = accion,
            Entidad = "Pedido", EntidadId = p.Id.ToString(), Descripcion = $"Pedido {p.Numero}",
            DetalleJson = System.Text.Json.JsonSerializer.Serialize(detalle),
        });
}
