using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record ResumenLectura(int Leidos, int Nuevos, int Actualizados, bool CargaInicial);
/// <summary>Qué pasó en una relectura por Id: cuántos se leyeron, se cerraron solos, quedan por registrar y volvieron a «Por preparar».</summary>
public sealed record ResumenRelectura(int Leidos, int CerradosSolos, int PorRegistrar, int PorPreparar);

/// <summary>Lee pedidos de Tienda Nube: la carga inicial, la revisión por fecha de modificación y los avisos de los webhooks.</summary>
public sealed class LecturaTiendaNube(AppDbContext db, ClienteTiendaNube cliente, SecretosTiendaNube secretos, ImportadorPedidos importador,
    ILogger<LecturaTiendaNube> log)
{
    /// <summary>La revisión vuelve a pedir un poco antes de lo último leído: un pedido modificado justo en el corte no se pierde.</summary>
    public static readonly TimeSpan Margen = TimeSpan.FromMinutes(10);
    public const int IntentosMaximos = 10;
    public static readonly string[] EventosDePedidos =
        ["order/created", "order/paid", "order/updated", "order/packed", "order/fulfilled", "order/cancelled", "order/edited", "order/voided"];

    private async Task<(ConexionTiendaNube Conexion, long Tienda, string Token)?> Conectada(CancellationToken ct)
    {
        var c = await db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        return c is { IdTienda: { } tienda } && secretos.Token(c) is { } token ? (c, tienda, token) : null;
    }

    /// <summary>La primera vez, los pagados sin embalar; después, lo modificado desde la última revisión. Sólo con la lectura activa.</summary>
    public async Task<ResumenLectura?> Revisar(CancellationToken ct)
    {
        if (await Conectada(ct) is not { Conexion.Activa: true } conexion) return null;
        var revision = await db.RevisionesTiendaNube.SingleOrDefaultAsync(ct);
        if (revision is null) db.RevisionesTiendaNube.Add(revision = new RevisionTiendaNube());
        var inicio = DateTimeOffset.UtcNow;
        var inicial = revision.CargaInicialEn is null;
        try
        {
            List<(string, string?)> filtros = inicial
                // Sin filtrar por envío: los parcialmente embalados o despachados también entran (falta preparar el resto).
                // Los embalados o despachados del todo los descarta el importador.
                ? [("payment_status", "paid"), ("status", "open")]
                : [("updated_at_min", (revision.ModificadosDesde ?? inicio).Subtract(Margen).ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture))];
            var crudos = await cliente.Pedidos(conexion.Tienda, conexion.Token, filtros, ct);
            int nuevos = 0, actualizados = 0;
            var ultima = revision.ModificadosDesde;
            foreach (var leido in crudos.Select(LectorTiendaNube.Pedido).OfType<PedidoLeido>().OrderBy(p => p.ModificadoEn))
            {
                var r = await importador.Aplicar(leido, inicial, revision.CargaInicialEn, ct);
                if (r == ResultadoImportacion.Nuevo) nuevos++;
                if (r == ResultadoImportacion.Actualizado) actualizados++;
                if (ultima is null || leido.ModificadoEn > ultima) ultima = leido.ModificadoEn;
            }
            if (inicial) revision.CargaInicialEn = inicio;
            // La carga inicial no filtra por fecha: la próxima revisión sigue desde que empezó.
            revision.ModificadosDesde = inicial || ultima is null || ultima > inicio ? inicio : ultima;
            revision.UltimaRevisionEn = revision.UltimaExitosaEn = DateTimeOffset.UtcNow;
            revision.UltimoError = null;
            await db.SaveChangesAsync(ct);
            log.LogInformation("Tienda Nube: {Leidos} pedidos leídos ({Nuevos} nuevos, {Actualizados} actualizados){Inicial}.", crudos.Count, nuevos, actualizados,
                inicial ? ", carga inicial" : "");
            return new ResumenLectura(crudos.Count, nuevos, actualizados, inicial);
        }
        catch (TiendaNubeException ex)
        {
            db.ChangeTracker.Clear();
            var r = await db.RevisionesTiendaNube.SingleOrDefaultAsync(ct);
            if (r is null) db.RevisionesTiendaNube.Add(r = new RevisionTiendaNube());
            (r.UltimaRevisionEn, r.UltimoError) = (DateTimeOffset.UtcNow, ex.Message);
            // Bloqueada por la lista de IP: reintentar no sirve hasta que se agregue la IP. Se pausa la lectura.
            if (ex.Tipo == TipoErrorTiendaNube.IpBloqueada && await db.ConexionesTiendaNube.SingleOrDefaultAsync(ct) is { } c)
            {
                c.Activa = false;
                r.UltimoError += " La lectura quedó en pausa: activala de nuevo cuando esté resuelto.";
            }
            await db.SaveChangesAsync(ct);
            log.LogWarning("Tienda Nube: falló la revisión de pedidos ({Motivo}).", ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Vuelve a leer por Id los pedidos sin despachar (y los que falta registrar de dónde salieron). La revisión por fecha no
    /// los trae si Tienda Nube no los modificó: así se destraban los que quedaron marcados con la regla anterior, y se corrige
    /// cualquier cambio que se haya perdido. De a uno, respetando el límite de consultas (lo maneja el cliente).
    /// </summary>
    public async Task<ResumenRelectura> Releer(CancellationToken ct)
    {
        var nada = new ResumenRelectura(0, 0, 0, 0);
        if (await Conectada(ct) is not { Conexion.Activa: true } conexion) return nada;
        var revision = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        if (revision?.CargaInicialEn is not { } cargaInicial) return nada;
        var ids = await db.Pedidos.AsNoTracking().Where(p => !p.Cancelado && (p.Estado != EstadoPedido.Despachado || p.SalioSinRegistrar))
            .OrderBy(p => p.Numero).Select(p => p.IdTiendaNube).ToListAsync(ct);
        int cerradosSolos = 0, porRegistrar = 0, aPorPreparar = 0;
        // Cómo está cada pedido, antes y después de leerlo: así el resumen dice qué pasó, también con los que ya estaban marcados.
        async Task<(EstadoPedido Estado, bool Marcado)> Como(long id)
        {
            var p = await db.Pedidos.AsNoTracking().Where(p => p.IdTiendaNube == id).Select(p => new { p.Estado, p.SalioSinRegistrar }).SingleAsync(ct);
            return (p.Estado, p.SalioSinRegistrar);
        }
        foreach (var id in ids)
        {
            JsonElement crudo;
            try { crudo = await cliente.Pedido(conexion.Tienda, conexion.Token, id, ct); }
            catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoEncontrado) { continue; }
            if (LectorTiendaNube.Pedido(crudo) is not { } leido) continue;
            var antes = await Como(id);
            await importador.Aplicar(leido, cargaInicial: false, cargaInicial, ct);
            db.ChangeTracker.Clear();
            var despues = await Como(id);
            if (despues.Marcado) porRegistrar++;
            else if (despues.Estado == EstadoPedido.Despachado && (antes.Estado != EstadoPedido.Despachado || antes.Marcado)) cerradosSolos++;
            else if (despues.Estado == EstadoPedido.PorPreparar && (antes.Marcado || antes.Estado != EstadoPedido.PorPreparar)) aPorPreparar++;
        }
        var r = await db.RevisionesTiendaNube.SingleAsync(ct);
        r.RelecturaEn = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Tienda Nube: se volvieron a leer {Cuantos} pedidos sin despachar: {CerradosSolos} se cerraron solos, {PorRegistrar} quedan por registrar de dónde salieron y {PorPreparar} volvieron a «Por preparar».",
            ids.Count, cerradosSolos, porRegistrar, aPorPreparar);
        return new ResumenRelectura(ids.Count, cerradosSolos, porRegistrar, aPorPreparar);
    }

    /// <summary>
    /// Busca un pedido por número (<c>q</c> busca también en el nombre o el correo del comprador: vale sólo el número exacto).
    /// La tienda tiene que estar conectada.
    /// </summary>
    public async Task<PedidoLeido?> BuscarPorNumero(long numero, CancellationToken ct)
    {
        if (await Conectada(ct) is not { } conexion) return null;
        var crudos = await cliente.Pedidos(conexion.Tienda, conexion.Token, [("q", numero.ToString(CultureInfo.InvariantCulture))], ct, maximo: 200);
        return crudos.Select(LectorTiendaNube.Pedido).OfType<PedidoLeido>().FirstOrDefault(p => p.Numero == numero);
    }

    /// <summary>Los avisos pendientes, del más viejo al más nuevo. Cada uno se procesa aparte: si uno falla, se reintenta después.</summary>
    public async Task<int> ProcesarAvisos(CancellationToken ct)
    {
        var pendientes = await db.AvisosTiendaNube.Where(a => a.ProcesadoEn == null && a.Intentos < IntentosMaximos).OrderBy(a => a.Id).Take(100).ToListAsync(ct);
        var hechos = 0;
        foreach (var aviso in pendientes)
        {
            try
            {
                await Procesar(aviso, ct);
                aviso.ProcesadoEn = DateTimeOffset.UtcNow;
                aviso.Error = null;
                hechos++;
            }
            catch (TiendaNubeException ex)
            {
                aviso.Intentos++;
                aviso.Error = ex.Message;
            }
            db.ChangeTracker.Entries().Where(e => e.Entity is not AvisoTiendaNube).ToList().ForEach(e => e.State = EntityState.Detached);
            await db.SaveChangesAsync(ct);
        }
        return hechos;
    }

    private async Task Procesar(AvisoTiendaNube aviso, CancellationToken ct)
    {
        switch (aviso.Evento)
        {
            case "store/redact" or "app/store_redact" or "app/uninstalled":
                // La tienda desinstaló la aplicación: se deja de leer y se borran los nombres de los compradores.
                await db.Pedidos.ExecuteUpdateAsync(s => s.SetProperty(p => p.Comprador, (string?)null), ct);
                if (await db.ConexionesTiendaNube.SingleOrDefaultAsync(ct) is { } c)
                {
                    (c.TokenCifrado, c.TokenUltimos4, c.Activa) = (null, null, false);
                    await db.SaveChangesAsync(ct);
                }
                return;
            case "customers/redact" or "customer/redact":
            {
                var ids = Ids(aviso.PedidosJson);
                await db.Pedidos.Where(p => ids.Contains(p.IdTiendaNube)).ExecuteUpdateAsync(s => s.SetProperty(p => p.Comprador, (string?)null), ct);
                return;
            }
            case "customers/data_request":
                // No hay nada que mandar solo: queda a la vista del administrador, que responde a la tienda.
                return;
        }
        if (!aviso.Evento.StartsWith("order/", StringComparison.Ordinal) || aviso.IdRecurso is not { } id) return;
        if (await Conectada(ct) is not { Conexion.Activa: true } conexion) return;
        JsonElement crudo;
        try { crudo = await cliente.Pedido(conexion.Tienda, conexion.Token, id, ct); }
        catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoEncontrado) { return; }
        if (LectorTiendaNube.Pedido(crudo) is not { } leido) return;
        var revision = await db.RevisionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        // Antes de la carga inicial, los avisos no cargan nada: la carga inicial decide qué entra.
        if (revision?.CargaInicialEn is not { } cargaInicial) return;
        await importador.Aplicar(leido, cargaInicial: false, cargaInicial, ct);
    }

    public static List<long> Ids(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<List<long>>(json) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Da de alta los webhooks de pedidos que falten. Tienda Nube los exige en https y no acepta localhost.</summary>
    public async Task<int> RegistrarWebhooks(string urlPublica, CancellationToken ct)
    {
        if (await Conectada(ct) is not { Conexion.Modo: ModoConexionTiendaNube.Portal } conexion) return 0;
        var url = $"{urlPublica.TrimEnd('/')}/api/tiendanube/webhooks";
        var existentes = await cliente.Webhooks(conexion.Tienda, conexion.Token, ct);
        var ya = existentes.ValueKind == JsonValueKind.Array
            ? existentes.EnumerateArray().Where(w => LectorTiendaNube.Texto(w, "url") == url).Select(w => LectorTiendaNube.Texto(w, "event")).ToHashSet()
            : [];
        var creados = 0;
        foreach (var evento in EventosDePedidos.Where(e => !ya.Contains(e)))
        {
            await cliente.CrearWebhook(conexion.Tienda, conexion.Token, evento, url, ct);
            creados++;
        }
        return creados;
    }
}

/// <summary>
/// Corre la lectura: cada pocos segundos procesa los avisos y, cada 2 minutos (<c>TiendaNube:MinutosEntreRevisiones</c>),
/// revisa los pedidos modificados (sin webhooks, por ejemplo en una máquina local, es la única fuente): es una sola consulta
/// paginada, muy lejos del límite de Tienda Nube. Una vez al publicar y después cada hora (<c>TiendaNube:MinutosEntreRelecturas</c>)
/// vuelve a leer por Id los que no están despachados. Un webhook la despierta enseguida.
/// </summary>
public sealed class ServicioTiendaNube(IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<ServicioTiendaNube> log) : BackgroundService
{
    private readonly Channel<bool> despertar = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly SemaphoreSlim uno = new(1, 1);
    private DateTimeOffset? ultimaRevision;

    /// <summary>Ni la configuración ni «Actualizar ahora» revisan más seguido que esto.</summary>
    public static readonly TimeSpan MinimoEntreRevisiones = TimeSpan.FromSeconds(30);
    public TimeSpan EntreRevisiones =>
        TimeSpan.FromMinutes(configuracion.GetValue("TiendaNube:MinutosEntreRevisiones", 2.0)) is var t && t < MinimoEntreRevisiones ? MinimoEntreRevisiones : t;
    public TimeSpan EntreRelecturas => TimeSpan.FromMinutes(configuracion.GetValue("TiendaNube:MinutosEntreRelecturas", 60.0));

    private async Task<bool> RelecturaPendiente(AsyncServiceScope scope, CancellationToken ct)
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var en = await db.RevisionesTiendaNube.AsNoTracking().Select(r => r.RelecturaEn).SingleOrDefaultAsync(ct);
        return en is null || DateTimeOffset.UtcNow - en >= EntreRelecturas;
    }

    public void Despertar() => despertar.Writer.TryWrite(true);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var segundos = configuracion.GetValue("TiendaNube:RevisarCadaSegundos", 20.0);
        if (segundos <= 0) return;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                espera.CancelAfter(TimeSpan.FromSeconds(segundos));
                try { await despertar.Reader.ReadAsync(espera.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                try { await Ciclo(forzarRevision: false, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Falló la lectura de Tienda Nube."); }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Los avisos siempre; la revisión si pasó su tiempo o se pide; la relectura si pasó una hora. De a una por vez.</summary>
    public async Task<ResumenLectura?> Ciclo(bool forzarRevision, CancellationToken ct)
    {
        await uno.WaitAsync(ct);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var lectura = scope.ServiceProvider.GetRequiredService<LecturaTiendaNube>();
            await lectura.ProcesarAvisos(ct);
            if (!forzarRevision && ultimaRevision is { } u && DateTimeOffset.UtcNow - u < EntreRevisiones) return null;
            ResumenLectura? resumen;
            try { resumen = await lectura.Revisar(ct); }
            finally { ultimaRevision = DateTimeOffset.UtcNow; }
            if (resumen is not null && !resumen.CargaInicial && await RelecturaPendiente(scope, ct)) await lectura.Releer(ct);
            // Las fotos van al final y no frenan nada: si Tienda Nube falla, se reintenta en la vuelta siguiente.
            if (resumen is not null)
                try { await scope.ServiceProvider.GetRequiredService<FotosTiendaNube>().Actualizar(ct); }
                catch (TiendaNubeException ex) { log.LogWarning("No se pudieron leer las fotos de Tienda Nube: {Motivo}", ex.Message); }
            return resumen;
        }
        finally { uno.Release(); }
    }
}
