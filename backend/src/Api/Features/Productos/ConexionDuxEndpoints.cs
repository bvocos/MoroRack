using System.Security.Claims;
using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Productos;

public sealed record PedidoToken(string? Token);
public sealed record PedidoConexion(long? IdDeposito, bool Activa, int FrecuenciaMinutos);
public sealed record PedidoSincronizar(bool AceptarFaltantes);

/// <summary>Conexión con Dux: la configura un administrador; sincronizar a mano tiene su permiso.</summary>
public static class ConexionDuxEndpoints
{
    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/dux").WithTags("Dux");
        grupo.MapGet("/estado", Estado).RequerirPermiso("productos.ver");
        grupo.MapPost("/sincronizar", Sincronizar).RequerirPermiso("productos.sincronizar");
        grupo.MapGet("/", Ver).SoloAdministrador();
        grupo.MapPut("/token", GuardarToken).SoloAdministrador();
        grupo.MapGet("/depositos", Depositos).SoloAdministrador();
        grupo.MapPut("/", Guardar).SoloAdministrador();
    }

    private static Task<ConexionDux?> Conexion(AppDbContext db, CancellationToken ct) => db.ConexionesDux.SingleOrDefaultAsync(ct);

    /// <summary>502 con el motivo. Nunca 401: el panel lo tomaría como una sesión vencida.</summary>
    private static IResult Falla(DuxException ex) => Results.Problem(statusCode: 502, title: ex.Message);

    private static async Task<IResult> Estado(AppDbContext db, TokenDux tokens, CancellationToken ct)
    {
        var conexion = await Conexion(db, ct);
        var ultima = await db.SincronizacionesDux.AsNoTracking().OrderByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        var cortada = DateTimeOffset.UtcNow - ServicioDux.DuracionMaxima;
        var activos = db.Articulos.Where(a => a.Activo);
        return Results.Ok(new
        {
            configurada = tokens.Obtener(conexion) is not null && conexion!.IdDeposito is not null,
            deposito = conexion?.Deposito,
            automatica = conexion?.Activa ?? false,
            enCurso = ultima is { Estado: EstadoSincronizacion.EnCurso } && ultima.Inicio > cortada,
            ultimaExitosa = await db.SincronizacionesDux.Where(s => s.Estado == EstadoSincronizacion.Exitosa).MaxAsync(s => s.Fin, ct),
            ultima,
            articulos = await activos.CountAsync(ct),
            conStock = await activos.CountAsync(a => a.Stock > 0, ct),
            conStockSinCodigoBarra = await activos.CountAsync(a => a.Stock > 0 && a.CodigosBarra.Count == 0, ct),
        });
    }

    private static async Task<IResult> Sincronizar(PedidoSincronizar pedido, ClaimsPrincipal yo, ServicioDux servicio, CancellationToken ct) =>
        await servicio.Iniciar(yo.FindFirstValue("usuario") ?? "", pedido.AceptarFaltantes, ct) is { } motivo
            ? Results.Problem(statusCode: 409, title: motivo) : Results.Accepted();

    private static async Task<IResult> Ver(AppDbContext db, TokenDux tokens, CancellationToken ct)
    {
        var c = await Conexion(db, ct) ?? new ConexionDux();
        return Results.Ok(new
        {
            token = tokens.Obtener(c) is null ? null : c.TokenUltimos4, c.IdDeposito, c.Deposito, c.Activa, c.FrecuenciaMinutos,
            historial = await db.SincronizacionesDux.AsNoTracking().OrderByDescending(s => s.Id).Take(10).ToListAsync(ct),
        });
    }

    /// <summary>Prueba el token contra Dux y lo guarda sólo si funciona.</summary>
    private static async Task<IResult> GuardarToken(PedidoToken pedido, AppDbContext db, TokenDux tokens, DuxCliente dux, CancellationToken ct)
    {
        var token = pedido.Token?.Trim() ?? "";
        if (token.Length is < TokenDux.LargoMinimo or > TokenDux.LargoMaximo || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["token"] = ["Ese texto no parece un token de Dux. Copialo completo y sin espacios."] });
        try { await dux.Depositos(token, ct); }
        catch (DuxException ex) { return Falla(ex); }
        var conexion = await Conexion(db, ct);
        if (conexion is null) db.Add(conexion = new ConexionDux { Id = ConexionDux.IdUnico });
        tokens.Guardar(conexion, token);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Depositos(AppDbContext db, TokenDux tokens, DuxCliente dux, CancellationToken ct)
    {
        if (tokens.Obtener(await Conexion(db, ct)) is not { } token) return Results.Problem(statusCode: 409, title: "Falta cargar el token de Dux.");
        try
        {
            var depositos = (await dux.Depositos(token, ct)).Datos.Where(d => d.Habilitado).OrderBy(d => d.Deposito);
            return Results.Ok(depositos.Select(d => new { id = d.IdDeposito, nombre = d.Deposito }));
        }
        catch (DuxException ex) { return Falla(ex); }
    }

    private static async Task<IResult> Guardar(PedidoConexion pedido, ClaimsPrincipal yo, AppDbContext db, TokenDux tokens, DuxCliente dux,
        ServicioDux servicio, CancellationToken ct)
    {
        if (pedido.FrecuenciaMinutos is < ConexionDux.FrecuenciaMinima or > ConexionDux.FrecuenciaMaxima)
            return Results.ValidationProblem(new Dictionary<string, string[]>
                { ["frecuenciaMinutos"] = [$"La frecuencia va de {ConexionDux.FrecuenciaMinima} a {ConexionDux.FrecuenciaMaxima} minutos."] });
        if (pedido.IdDeposito is not { } idDeposito)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["idDeposito"] = ["Elegí el depósito."] });
        var conexion = await Conexion(db, ct);
        if (tokens.Obtener(conexion) is not { } token) return Results.Problem(statusCode: 409, title: "Falta cargar el token de Dux.");
        var cambiaDeposito = conexion!.IdDeposito != idDeposito;
        if (cambiaDeposito)
        {
            try
            {
                if ((await dux.Depositos(token, ct)).Datos.FirstOrDefault(d => d.IdDeposito == idDeposito) is not { } deposito)
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["idDeposito"] = ["Ese depósito no existe en Dux."] });
                conexion.IdDeposito = idDeposito;
                conexion.Deposito = deposito.Deposito;
            }
            catch (DuxException ex) { return Falla(ex); }
        }
        conexion.Activa = pedido.Activa;
        conexion.FrecuenciaMinutos = pedido.FrecuenciaMinutos;
        await db.SaveChangesAsync(ct);
        // El stock guardado es el del depósito anterior: se vuelve a leer ya mismo.
        if (cambiaDeposito) await servicio.Iniciar(yo.FindFirstValue("usuario") ?? "", aceptarFaltantes: false, ct);
        return Results.NoContent();
    }
}
