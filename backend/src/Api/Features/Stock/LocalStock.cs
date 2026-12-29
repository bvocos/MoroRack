using System.Security.Claims;
using System.Text.Json;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Stock;

public sealed record PedidoMarcarLocal(Guid ArticuloId, Guid? IdLectura);
public sealed record PedidoDeshacerLocal(Guid IdLectura);
public sealed record PedidoPasarAlLocal(Guid ArticuloId, Guid UbicacionId, decimal Cantidad, Guid? IdLectura);

/// <summary>
/// El local hecho fácil. Sigue lo decidido: LOCAL no es una ubicación del plano y lo que hay ahí se calcula con Dux; acá sólo se
/// marca. Guardar en el LOCAL (escanear muchos seguidos, con Deshacer), «Pasar al local» desde una ubicación (retira y marca
/// en una sola operación) y la sección «Local» con lo que está ahí.
/// </summary>
public static class LocalStock
{
    public const string Marcado = "Guardado en el local";
    public const string Desmarcado = "Deshecho: guardado en el local";
    public const string Pasado = "Pasó al local";
    public const string PaseDeshecho = "Deshecho: pasó al local";

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapPost("/local/marcar", Marcar).RequerirPermiso("stock.mover");
        grupo.MapPost("/local/deshacer", Deshacer).RequerirPermiso("stock.mover");
        grupo.MapPost("/local/pasar", Pasar).RequerirPermiso("stock.mover");
        grupo.MapGet("/local", Listar).RequerirPermiso("stock.ver");
    }

    private static IResult Invalido(string campo, string mensaje) => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static string Descripcion(Articulo a) => a.Visible();

    private static RegistroAuditoria Registro(ClaimsPrincipal persona, Articulo a, string accion, object detalle, DateTimeOffset? fecha = null) => new()
    {
        FechaHora = fecha ?? DateTimeOffset.UtcNow, UsuarioId = persona.IdUsuario(), Usuario = persona.FindFirstValue("usuario") ?? "",
        Accion = accion, Entidad = "Articulo", EntidadId = a.Id.ToString(), Descripcion = Descripcion(a),
        DetalleJson = JsonSerializer.Serialize(detalle, StockEndpoints.Json),
    };

    /// <summary>
    /// La marca, con la fecha, y la primera y la última vez que pasó al local (se conservan aunque después se quite la marca).
    /// Devuelve si ya estaba (Deshacer no la quita si ya estaba).
    /// </summary>
    public static bool Poner(Articulo a, DateTimeOffset? cuando = null)
    {
        if (a.EnLocal) return true;
        var ahora = cuando ?? DateTimeOffset.UtcNow;
        (a.EnLocal, a.EnLocalDesde, a.UltimaVezLocal) = (true, ahora, ahora);
        a.PrimeraVezLocal ??= ahora;
        return false;
    }

    private static async Task<object> Vista(AppDbContext db, Articulo a, CancellationToken ct)
    {
        var e = await Existencias.De(db, a, ct);
        return new { articulo = StockEndpoints.Datos(a), local = e.DatosLocal(), ubicado = e.Ubicado };
    }

    private static Task<RegistroAuditoria?> PorLectura(AppDbContext db, string accion, Guid idLectura, CancellationToken ct)
    {
        var texto = $"\"idLectura\":\"{idLectura}\"";
        return db.RegistrosAuditoria.AsNoTracking().Where(r => r.Entidad == "Articulo" && r.Accion == accion && r.DetalleJson!.Contains(texto))
            .OrderBy(r => r.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Guardar en el LOCAL: el producto queda marcado «en el local», sin ubicación ni cantidad. Con el mismo identificador de
    /// lectura (un reintento por un corte) contesta lo mismo y no se registra dos veces.
    /// </summary>
    private static async Task<IResult> Marcar(PedidoMarcarLocal p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (p.IdLectura is { } l && await PorLectura(db, Marcado, l, ct) is { } anterior)
        {
            if (anterior.EntidadId != p.ArticuloId.ToString()) return StockEndpoints.Conflicto("lecturaRepetida", "Esa lectura ya se registró con otro producto.");
            var ya = await db.Articulos.AsNoTracking().SingleAsync(a => a.Id == p.ArticuloId, ct);
            var detalle = JsonDocument.Parse(anterior.DetalleJson!).RootElement;
            return Results.Ok(new { repetido = true, yaEstaba = detalle.GetProperty("yaEstaba").GetBoolean(), idLectura = l, vista = await Vista(db, ya, ct) });
        }
        if (await db.Articulos.SingleOrDefaultAsync(a => a.Id == p.ArticuloId, ct) is not { } articulo) return Results.NotFound();
        if (articulo.NoSeGuarda) return StockEndpoints.Conflicto("noSeGuarda", $"{articulo.Visible()} está marcado «no se guarda en el depósito»: no es un producto del local.");
        var lectura = p.IdLectura ?? Guid.NewGuid();
        var (primeraAntes, ultimaAntes) = (articulo.PrimeraVezLocal, articulo.UltimaVezLocal);
        var ahora = DateTimeOffset.UtcNow;
        var yaEstaba = Poner(articulo, ahora);
        db.RegistrosAuditoria.Add(Registro(persona, articulo, Marcado, new { idLectura = lectura, yaEstaba, primeraAntes, ultimaAntes, EnLocal = new { antes = yaEstaba, ahora = true } }, ahora));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { repetido = false, yaEstaba, idLectura = lectura, vista = await Vista(db, articulo, ct) });
    }

    /// <summary>
    /// Deshace una lectura de «Guardar en el LOCAL»: la marca y las fechas se rearman con lo que sigue vigente, así que se quita
    /// sólo si no queda otra marca o pase que la sostenga y nadie la cambió después. Repetido, contesta lo mismo.
    /// </summary>
    private static async Task<IResult> Deshacer(PedidoDeshacerLocal p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await PorLectura(db, Marcado, p.IdLectura, ct) is not { } marcado) return Results.NotFound();
        var idArticulo = Guid.Parse(marcado.EntidadId);
        var articulo = await db.Articulos.SingleAsync(a => a.Id == idArticulo, ct);
        if (await PorLectura(db, Desmarcado, p.IdLectura, ct) is not null)
            return Results.Ok(new { repetido = true, quitada = !articulo.EnLocal, vista = await Vista(db, articulo, ct) });
        // Fue un error de lectura: la marca y las fechas salen de lo que sigue vigente, como si esa lectura no hubiera pasado.
        var antes = articulo.EnLocal;
        await Reconstruir(db, articulo, marcado, ct);
        var quitar = antes && !articulo.EnLocal;
        db.RegistrosAuditoria.Add(Registro(persona, articulo, Desmarcado, new { idLectura = p.IdLectura, quitada = quitar, EnLocal = new { antes, ahora = articulo.EnLocal } }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { repetido = false, quitada = quitar, vista = await Vista(db, articulo, ct) });
    }

    /// <summary>
    /// Se deshizo el movimiento de un «Pasar al local» (en <c>StockEndpoints.Deshacer</c>, en la misma transacción): rearma la marca
    /// y las fechas con lo que sigue vigente, la misma regla que Deshacer de «Guardar en el LOCAL». La marca puede quedar, pero el
    /// pase deshecho no cuenta como que pasó por el local. Devuelve si quitó la marca (null si no era un pase).
    /// </summary>
    internal static async Task<bool?> DeshacerPase(AppDbContext db, ClaimsPrincipal persona, Articulo articulo, Guid idLectura, CancellationToken ct)
    {
        if (await PorLectura(db, Pasado, idLectura, ct) is not { } pase || pase.EntidadId != articulo.Id.ToString()) return null;
        var antes = articulo.EnLocal;
        await Reconstruir(db, articulo, pase, ct);
        var quitar = antes && !articulo.EnLocal;
        db.RegistrosAuditoria.Add(Registro(persona, articulo, PaseDeshecho, new { idLectura, quitada = quitar, EnLocal = new { antes, ahora = articulo.EnLocal } }));
        await db.SaveChangesAsync(ct);
        return quitar;
    }

    /// <summary>
    /// La marca y la primera y la última vez en el local, a partir de lo que sigue vigente: se repasan en orden las marcas a mano,
    /// «Guardar en el LOCAL» y los pases al local, sin los deshechos (ni <paramref name="deshecho"/>, que se está deshaciendo).
    /// Cuenta cada vez que el producto entra al local; una marca sobre algo que ya estaba no es una entrada nueva, salvo que lo
    /// que lo había puesto se haya deshecho. Lo de antes de la auditoría sale del primer registro (su «antes»), nunca de la copia
    /// que guarda cada registro posterior. La marca nunca se pone por esto: sólo puede quedar o quitarse.
    /// </summary>
    private static async Task Reconstruir(AppDbContext db, Articulo articulo, RegistroAuditoria deshecho, CancellationToken ct)
    {
        var id = articulo.Id.ToString();
        var registros = await db.RegistrosAuditoria.AsNoTracking().Where(r => r.Entidad == "Articulo" && r.EntidadId == id
                && (r.Accion == "Cambio" || r.Accion == Marcado || r.Accion == Pasado || r.Accion == Desmarcado || r.Accion == PaseDeshecho))
            .OrderBy(r => r.Id).ToListAsync(ct);
        static JsonElement Detalle(RegistroAuditoria r) => JsonDocument.Parse(r.DetalleJson).RootElement;
        static string? Lectura(RegistroAuditoria r) =>
            Detalle(r).TryGetProperty("idLectura", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        static bool? EnLocal(RegistroAuditoria r, string cual) =>
            Detalle(r).TryGetProperty("EnLocal", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty(cual, out var v)
                && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
        static DateTimeOffset? Fecha(RegistroAuditoria r, string nombre) =>
            Detalle(r).TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetDateTimeOffset() : null;
        var deshechas = registros.Where(r => r.Accion is Desmarcado or PaseDeshecho).Select(Lectura).OfType<string>().ToHashSet();
        var cambios = registros.Where(r => r.Accion is "Cambio" or Marcado or Pasado && EnLocal(r, "ahora") is not null).ToList();
        // Antes del primer registro: lo que había sin rastro en la auditoría.
        var primero = cambios.FirstOrDefault();
        var estado = primero is not null && EnLocal(primero, "antes") == true;
        DateTimeOffset? primera = primero is null ? articulo.PrimeraVezLocal : Fecha(primero, "primeraAntes");
        DateTimeOffset? ultima = primero is null ? articulo.UltimaVezLocal : Fecha(primero, "ultimaAntes");
        DateTimeOffset? desde = estado ? articulo.EnLocalDesde : null;
        foreach (var r in cambios)
        {
            if (r.Id == deshecho.Id || r.Accion != "Cambio" && Lectura(r) is { } l && deshechas.Contains(l)) continue;
            var ahora = EnLocal(r, "ahora")!.Value;
            if (ahora && !estado)
            {
                primera = primera is { } p && p <= r.FechaHora ? p : r.FechaHora;
                ultima = ultima is { } u && u >= r.FechaHora ? u : r.FechaHora;
                desde = r.FechaHora;
            }
            if (!ahora) desde = null;
            estado = ahora;
        }
        articulo.PrimeraVezLocal = primera;
        articulo.UltimaVezLocal = ultima;
        if (articulo.EnLocal && !estado) (articulo.EnLocal, articulo.EnLocalDesde) = (false, null);
        else if (articulo.EnLocal && desde is not null) articulo.EnLocalDesde = desde;
    }

    /// <summary>
    /// «Pasar al local» desde una ubicación: en una sola operación retira esa cantidad del depósito y marca el producto Local.
    /// Con el mismo identificador de lectura (un corte de wifi y el reintento) no retira dos veces.
    /// </summary>
    private static async Task<IResult> Pasar(PedidoPasarAlLocal p, AppDbContext db, ClaimsPrincipal persona, CancellationToken ct)
    {
        if (p.Cantidad <= 0 || p.Cantidad > StockEndpoints.CantidadMaxima || decimal.Round(p.Cantidad, 3) != p.Cantidad)
            return Invalido("cantidad", "La cantidad tiene que ser mayor que cero, con hasta tres decimales.");
        var lectura = p.IdLectura ?? Guid.NewGuid();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StockEndpoints.Cerrar(db, ct);
        if (await db.Movimientos.AsNoTracking().SingleOrDefaultAsync(m => m.IdLectura == lectura, ct) is { } anterior)
        {
            if (anterior.ArticuloId != p.ArticuloId || anterior.Cantidad != p.Cantidad || anterior.DesdeId != p.UbicacionId || anterior.HaciaId != null)
                return StockEndpoints.Conflicto("lecturaRepetida", "Esa lectura ya se registró con otro producto, cantidad o ubicación.");
            var ya = await db.Articulos.AsNoTracking().SingleAsync(a => a.Id == p.ArticuloId, ct);
            return Results.Ok(new { repetido = true, idLectura = lectura, quedan = await Saldos.De(db, p.UbicacionId, p.ArticuloId, ct), vista = await Vista(db, ya, ct) });
        }
        if (await db.Articulos.SingleOrDefaultAsync(a => a.Id == p.ArticuloId, ct) is not { } articulo) return Results.NotFound();
        if (articulo.NoSeGuarda) return StockEndpoints.Conflicto("noSeGuarda", $"{articulo.Visible()} está marcado «no se guarda en el depósito»: no es un producto del local.");
        var r = await StockEndpoints.Registrar(db, persona, articulo, p.Cantidad, p.UbicacionId, null, MotivoMovimiento.Retirar, "Pasó al local", null, lectura, ct);
        if (r.Error is not null) return r.Error;
        var (primeraAntes, ultimaAntes) = (articulo.PrimeraVezLocal, articulo.UltimaVezLocal);
        var ahora = DateTimeOffset.UtcNow;
        var yaEstaba = Poner(articulo, ahora);
        var codigo = (await StockEndpoints.Fichas(db, [p.UbicacionId], ct))[p.UbicacionId].Codigo;
        db.RegistrosAuditoria.Add(Registro(persona, articulo, Pasado, new { idLectura = lectura, cantidad = p.Cantidad, desde = codigo, yaEstaba, primeraAntes, ultimaAntes, EnLocal = new { antes = yaEstaba, ahora = true } }, ahora));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { repetido = false, idLectura = lectura, quedan = await Saldos.De(db, p.UbicacionId, p.ArticuloId, ct), vista = await Vista(db, articulo, ct) });
    }

    /// <summary>
    /// La sección «Local»: los productos marcados, con lo que hay según Dux, si también hay en el depósito y dónde, y desde cuándo.
    /// Filtra por texto (código, nombre, código de barras), marca, categoría y si hay o no en el depósito.
    /// </summary>
    private static async Task<IResult> Listar(string? buscar, string? marca, string? categoria, string? deposito, AppDbContext db, CancellationToken ct)
    {
        var consulta = db.Articulos.AsNoTracking().Where(a => a.EnLocal);
        var texto = buscar?.Trim() ?? "";
        if (texto.Length > 200) texto = texto[..200];
        if (texto.Length > 0)
        {
            var porBarras = consulta.Where(a => a.CodigosBarra.Contains(texto));
            if (await porBarras.AnyAsync(ct)) consulta = porBarras;
            else
                foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    consulta = consulta.Where(a => a.Busqueda.Contains(palabra));
        }
        var todos = await db.Articulos.AsNoTracking().Where(a => a.EnLocal).Select(a => new { a.MarcaLocal, a.CategoriaLocal }).ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(marca)) consulta = consulta.Where(a => a.MarcaLocal == marca);
        if (!string.IsNullOrWhiteSpace(categoria)) consulta = consulta.Where(a => a.CategoriaLocal == categoria);
        var articulos = await consulta.OrderBy(a => a.Codigo).ThenBy(a => a.Talle).ThenBy(a => a.Color).Take(5000).ToListAsync(ct);
        var ids = articulos.Select(a => a.Id).ToArray();
        var existencias = await Existencias.De(db, articulos, ct);
        var saldos = (await Saldos.Calcular(db, articulos: ids, ct: ct)).Where(s => s.Cantidad > 0).ToList();
        var fichas = await StockEndpoints.Fichas(db, saldos.Select(s => s.UbicacionId).Distinct(), ct);
        var plantas = await db.Plantas.ToDictionaryAsync(x => x.Id, x => x.Establecimiento + " · " + x.Nombre, ct);
        var donde = saldos.ToLookup(s => s.ArticuloId);
        var filas = articulos.Select(a => new
        {
            articulo = StockEndpoints.Datos(a),
            local = existencias[a.Id].DatosLocal(),
            ubicado = existencias[a.Id].Ubicado,
            ubicaciones = donde[a.Id].OrderBy(s => fichas[s.UbicacionId].Codigo, StringComparer.Ordinal)
                .Select(s => new { codigo = fichas[s.UbicacionId].Codigo, plantaId = fichas[s.UbicacionId].PlantaId, planta = plantas.GetValueOrDefault(fichas[s.UbicacionId].PlantaId ?? Plano.IdUnico), s.Cantidad }).ToList(),
            desde = a.EnLocalDesde,
        });
        if (deposito == "con") filas = filas.Where(f => f.ubicado > 0);
        if (deposito == "sin") filas = filas.Where(f => f.ubicado <= 0);
        var lista = filas.ToList();
        return Results.Ok(new
        {
            total = lista.Count,
            filas = lista,
            marcas = todos.Select(t => t.MarcaLocal).OfType<string>().Distinct().Order().ToList(),
            categorias = todos.Select(t => t.CategoriaLocal).OfType<string>().Distinct().Order().ToList(),
        });
    }
}
