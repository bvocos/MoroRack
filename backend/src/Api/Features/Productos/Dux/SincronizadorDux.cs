using System.Globalization;
using System.Text;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.Features.Productos.Dux;

/// <summary>
/// Copia de Dux los artículos habilitados y su stock en el depósito elegido. Lee todo antes de tocar la base: si una página
/// falla, no cambia nada. Es de sólo lectura: nunca escribe en Dux.
/// </summary>
public sealed class SincronizadorDux(AppDbContext db, DuxCliente dux, ILogger<SincronizadorDux> log)
{
    /// <summary>Con menos artículos activos que éstos no se controla la caída.</summary>
    public const int MinimoParaControlar = 20;

    public async Task Ejecutar(SincronizacionDux corrida, string token, long idDeposito, bool aceptarFaltantes, CancellationToken ct)
    {
        try
        {
            var crudos = (await dux.Items(token, idListaPrecio: null, idDeposito, habilitados: true, actualizadosDesde: null, ct)).Datos;
            var contexto = new ContextoItemsDux(IdListaPrecio: null, idDeposito, ListaIncluyeIva: true);
            var leidos = crudos.Select(i => TraductorDux.Item(i, contexto)).Where(i => i.CodItem.Length > 0 && i.Habilitado)
                .SelectMany(i => i.Detalles.Select(d => (Item: i, Detalle: d)))
                // Repetidos por un corrimiento de las páginas mientras se leía: cuentan una vez.
                .DistinctBy(x => (x.Item.CodItem, x.Detalle.IdDetItem)).ToList();
            var actuales = await db.Articulos.ToDictionaryAsync(a => (a.Codigo, a.IdDetalle), ct);
            corrida.Leidos = leidos.Count;

            var activos = actuales.Values.Count(a => a.Activo);
            if (leidos.Count == 0 || (!aceptarFaltantes && activos >= MinimoParaControlar && leidos.Count < activos / 2))
            {
                corrida.PideConfirmacion = leidos.Count > 0;
                throw new DuxException(TipoErrorDux.RespuestaInvalida, leidos.Count == 0
                    ? "Dux no devolvió ningún artículo. No se cambió nada."
                    : $"Dux devolvió {leidos.Count} artículos y había {activos}. Por las dudas, no se cambió nada.");
            }

            var vistos = new HashSet<Guid>();
            foreach (var (item, detalle) in leidos)
            {
                if (!actuales.TryGetValue((item.CodItem, detalle.IdDetItem), out var a))
                {
                    a = new Articulo { Codigo = item.CodItem, IdDetalle = detalle.IdDetItem };
                    db.Add(a);
                    corrida.Nuevos++;
                }
                vistos.Add(a.Id);
                var barras = item.TieneTalleOColor ? (detalle.CodigoBarra is { } c ? [c] : []) : item.CodigosBarra.ToList();
                a.Nombre = item.Nombre;
                a.Talle = detalle.Talle;
                a.Color = detalle.Color;
                if (!a.CodigosBarra.SequenceEqual(barras)) a.CodigosBarra = barras;
                a.Stock = detalle.Stock;
                a.Activo = true;
                // También los códigos generales de un ítem con talles: al escanear uno, aparecen todos sus talles.
                a.Busqueda = Normalizar(string.Join(' ', new[] { item.CodItem, item.Nombre, detalle.Talle, detalle.Color }.Concat(barras).Concat(item.CodigosBarra).Distinct()));
            }
            foreach (var a in actuales.Values.Where(a => a.Activo && !vistos.Contains(a.Id)))
            {
                a.Activo = false;
                a.Stock = null;
                corrida.DadosDeBaja++;
            }
            db.ChangeTracker.DetectChanges();
            corrida.Cambiados = db.ChangeTracker.Entries<Articulo>().Count(e => e.State == EntityState.Modified) - corrida.DadosDeBaja;
            corrida.Estado = EstadoSincronizacion.Exitosa;
            corrida.Fin = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            log.LogInformation("Sincronización con Dux ({Origen}): exitosa, {Leidos} artículos leídos en {Segundos:0.0} s ({Nuevos} nuevos, {Cambiados} cambiados, {DadosDeBaja} dados de baja).",
                corrida.Origen, corrida.Leidos, Segundos(corrida), corrida.Nuevos, corrida.Cambiados, corrida.DadosDeBaja);
        }
        catch (Exception ex)
        {
            // Se descarta todo lo que estaba por guardarse; sólo queda el resultado de la corrida.
            db.ChangeTracker.Clear();
            corrida.Nuevos = corrida.Cambiados = corrida.DadosDeBaja = 0;
            corrida.Estado = EstadoSincronizacion.Fallida;
            corrida.Fin = DateTimeOffset.UtcNow;
            corrida.Error = ex is DuxException ? ex.Message : "Hubo un error inesperado. El detalle está en el registro de la API.";
            const string mensaje = "Sincronización con Dux ({Origen}): fallida, {Leidos} artículos leídos en {Segundos:0.0} s. {Error} (id_solicitud {Id})";
            if (ex is DuxException dx) log.LogWarning(mensaje, corrida.Origen, corrida.Leidos, Segundos(corrida), ex.Message, dx.IdSolicitud);
            else log.LogError(ex, mensaje, corrida.Origen, corrida.Leidos, Segundos(corrida), "Error inesperado.", null);
            db.Update(corrida);
            await db.SaveChangesAsync(CancellationToken.None);
        }
    }

    private static double Segundos(SincronizacionDux corrida) => ((corrida.Fin ?? DateTimeOffset.UtcNow) - corrida.Inicio).TotalSeconds;

    /// <summary>Minúsculas y sin acentos, para que «padel» encuentre «Pádel».</summary>
    public static string Normalizar(string texto) => string.Concat(texto.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
}

/// <summary>
/// Arranca las sincronizaciones, de a una por vez (también entre instancias de la API, con un cerrojo de PostgreSQL), y
/// corre las automáticas según la frecuencia configurada.
/// </summary>
public sealed class ServicioDux(IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<ServicioDux> log) : BackgroundService
{
    private const long Cerrojo = 0x4D_4F_52_4F_44_55_58; // "MORODUX"
    public const string Automatica = "automática";
    /// <summary>Una corrida más vieja que esto sin terminar se cortó (por ejemplo, por un despliegue).</summary>
    public static readonly TimeSpan DuracionMaxima = TimeSpan.FromMinutes(30);
    private Task enCurso = Task.CompletedTask;

    /// <summary>Termina cuando termina la última corrida iniciada en esta instancia.</summary>
    public Task EnCurso => enCurso;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var segundos = configuracion.GetValue("Dux:RevisarCadaSegundos", 60);
        if (segundos <= 0) return;
        using var reloj = new PeriodicTimer(TimeSpan.FromSeconds(segundos));
        try
        {
            while (await reloj.WaitForNextTickAsync(ct))
                try { await Revisar(ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Falló la revisión de la sincronización con Dux."); }
        }
        catch (OperationCanceledException) { }
    }

    public override async Task StopAsync(CancellationToken ct)
    {
        await base.StopAsync(ct);
        await Task.WhenAny(enCurso, Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None));
    }

    /// <summary>Si está activa y ya pasó la frecuencia desde la última, arranca una.</summary>
    public async Task<bool> Revisar(CancellationToken ct)
    {
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
            if (conexion is not { Activa: true, TokenCifrado: not null, IdDeposito: not null }) return false;
            var limite = DateTimeOffset.UtcNow.AddMinutes(-conexion.FrecuenciaMinutos);
            if (await db.SincronizacionesDux.AnyAsync(s => s.Inicio > limite, ct)) return false;
        }
        return await Iniciar(Automatica, aceptarFaltantes: false, ct) is null;
    }

    /// <summary>Arranca una corrida en segundo plano. Devuelve por qué no se pudo, o null si arrancó.</summary>
    public async Task<string?> Iniciar(string origen, bool aceptarFaltantes, CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        NpgsqlConnection? cerrojo = null;
        var entregado = false;
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var conexion = await db.ConexionesDux.AsNoTracking().SingleOrDefaultAsync(ct);
            var token = scope.ServiceProvider.GetRequiredService<TokenDux>().Obtener(conexion);
            if (token is null) return "Falta cargar el token de Dux.";
            if (conexion!.IdDeposito is not { } idDeposito) return "Falta elegir el depósito de Dux.";

            cerrojo = new NpgsqlConnection(db.Database.GetConnectionString());
            await cerrojo.OpenAsync(ct);
            await using (var tomar = new NpgsqlCommand($"SELECT pg_try_advisory_lock({Cerrojo})", cerrojo))
                if (await tomar.ExecuteScalarAsync(ct) is not true) return "Ya hay una sincronización en curso.";

            // Con el cerrojo tomado, cualquier otra «en curso» quedó cortada.
            await db.SincronizacionesDux.Where(s => s.Estado == EstadoSincronizacion.EnCurso).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Estado, EstadoSincronizacion.Fallida).SetProperty(x => x.Error, "Se interrumpió antes de terminar."), ct);
            var corrida = new SincronizacionDux { Inicio = DateTimeOffset.UtcNow, Estado = EstadoSincronizacion.EnCurso, Origen = origen };
            db.Add(corrida);
            await db.SaveChangesAsync(ct);

            var conexionCerrojo = cerrojo;
            // Sin el contexto del pedido: la corrida sigue aunque la persona cierre la pantalla.
            using (ExecutionContext.SuppressFlow())
                enCurso = Task.Run(async () =>
                {
                    try { await ActivatorUtilities.CreateInstance<SincronizadorDux>(scope.ServiceProvider).Ejecutar(corrida, token, idDeposito, aceptarFaltantes, CancellationToken.None); }
                    catch (Exception ex) { log.LogError(ex, "No se pudo guardar el resultado de la sincronización con Dux."); }
                    finally { await Soltar(conexionCerrojo); await scope.DisposeAsync(); }
                }, CancellationToken.None);
            entregado = true;
            return null;
        }
        finally
        {
            if (!entregado)
            {
                if (cerrojo is not null) await Soltar(cerrojo);
                await scope.DisposeAsync();
            }
        }
    }

    /// <summary>Suelta los cerrojos de la sesión antes de devolver la conexión al pool.</summary>
    private static async Task Soltar(NpgsqlConnection conexion)
    {
        if (conexion.State == System.Data.ConnectionState.Open)
        {
            await using var soltar = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", conexion);
            await soltar.ExecuteNonQueryAsync();
        }
        await conexion.DisposeAsync();
    }
}
