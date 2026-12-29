using System.Security.Cryptography;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Api.Features.Deposito;

/// <summary>
/// La imagen del croquis. Llega como cuerpo del pedido (sin formulario), se reconoce por su contenido y se sirve sólo con
/// sesión. Subirla o quitarla pide la versión del plano, la sube y la devuelve, igual que guardar el plano.
/// </summary>
public static class CroquisEndpoints
{
    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/croquis", Ver).RequerirPermiso("deposito.ver");
        grupo.MapPut("/croquis", Subir).RequerirPermiso("deposito.editar");
        grupo.MapDelete("/croquis", Quitar).RequerirPermiso("deposito.editar");
    }

    private static async Task<IResult> Ver(Guid? plantaId, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var plano = await db.Planos.AsNoTracking().SingleOrDefaultAsync(x => x.Id == (plantaId ?? Plano.IdUnico), ct);
        var imagen = await db.CroquisImagenes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == (plantaId ?? Plano.IdUnico), ct);
        if (plano?.CroquisHuella is null || imagen is null) return Results.NotFound();
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(imagen.Datos, imagen.Tipo, entityTag: new EntityTagHeaderValue($"\"{plano.CroquisHuella}\""));
    }

    private static IResult Invalido(string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["croquis"] = [mensaje] });

    private static IResult SinVersion() =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["version"] = ["Falta la versión del plano que tenés abierta."] });

    /// <summary>
    /// Toma el cerrojo del plano y compara la versión: cambiar el croquis también cambia la escala y la posición, así que
    /// quien tenga el plano abierto con la versión anterior no puede pisarlas sin enterarse.
    /// </summary>
    private static async Task<(Plano? Plano, IResult? Problema)> Bloquear(Guid? plantaId, AppDbContext db, int version, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PlanoEndpoints.CerrojoPlano})", ct);
        var plano = await db.Planos.SingleOrDefaultAsync(x => x.Id == (plantaId ?? Plano.IdUnico), ct);
        if (plano is null) return (null, Results.Problem(statusCode: 409, title: "Primero guardá el plano con sus medidas; después se sube el croquis."));
        return plano.Version != version ? (null, PlanoEndpoints.VersionVieja()) : (plano, null);
    }

    private static async Task<IResult> Subir(Guid? plantaId, HttpRequest pedido, int? version, AppDbContext db, CancellationToken ct)
    {
        const string demasiado = "La imagen pesa más de 10 MB. Exportala con menos resolución o como JPG.";
        if (version is null) return SinVersion();
        if (pedido.ContentLength > FormatoImagen.MaximoBytes) return Results.Problem(statusCode: 413, title: demasiado);

        using var memoria = new MemoryStream();
        var buffer = new byte[81920];
        int leidos;
        while ((leidos = await pedido.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (memoria.Length + leidos > FormatoImagen.MaximoBytes) return Results.Problem(statusCode: 413, title: demasiado);
            memoria.Write(buffer, 0, leidos);
        }
        var datos = memoria.ToArray();
        if (datos.Length == 0) return Invalido("No llegó ningún archivo.");
        if (FormatoImagen.Detectar(datos) is not { } formato) return Invalido("El archivo no es una imagen PNG, JPG o WebP. Si es un PDF o un SVG, exportalo como imagen.");
        // El navegador muestra la foto girada según el EXIF, pero las medidas leídas son las de antes de girar: la escala
        // quedaría distinta en cada eje. El panel la endereza antes de subirla; si llega sin enderezar, no se acepta.
        if (formato.Orientacion is { } orientacion && orientacion != 1)
            return Invalido("La foto llegó girada (orientación EXIF). Subila desde el panel, que la endereza, o guardala derecha desde otro programa.");

        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        var (plano, problema) = await Bloquear(plantaId, db, version.Value, ct);
        if (problema is not null) return problema;
        var imagen = await db.CroquisImagenes.SingleOrDefaultAsync(x => x.Id == (plantaId ?? Plano.IdUnico), ct);
        if (imagen is null) db.Add(imagen = new CroquisImagen { Id = plantaId ?? Plano.IdUnico });
        (imagen.Tipo, imagen.Datos, imagen.SubidaEn) = (formato.Tipo, datos, DateTimeOffset.UtcNow);
        plano!.CroquisTipo = formato.Tipo;
        (plano.CroquisAnchoPx, plano.CroquisAltoPx) = (formato.AnchoPx, formato.AltoPx);
        plano.CroquisHuella = Convert.ToHexStringLower(SHA256.HashData(datos))[..16];
        // Una imagen nueva entra entera en el plano, desde la esquina; después se fija la escala con una medida real.
        plano.CroquisEscala = Math.Min(plano.Ancho / formato.AnchoPx, plano.Largo / formato.AltoPx);
        (plano.CroquisX, plano.CroquisY) = (0, 0);
        plano.Version++;
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new
        {
            version = plano.Version, tipo = formato.Tipo, formato.AnchoPx, formato.AltoPx, huella = plano.CroquisHuella,
            escala = plano.CroquisEscala, x = plano.CroquisX, y = plano.CroquisY,
        });
    }

    private static async Task<IResult> Quitar(Guid? plantaId, int? version, AppDbContext db, CancellationToken ct)
    {
        if (version is null) return SinVersion();
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        var (plano, problema) = await Bloquear(plantaId, db, version.Value, ct);
        if (problema is not null) return problema;
        await db.CroquisImagenes.Where(i => i.Id == (plantaId ?? Plano.IdUnico)).ExecuteDeleteAsync(ct);
        (plano!.CroquisTipo, plano.CroquisAnchoPx, plano.CroquisAltoPx, plano.CroquisHuella) = (null, null, null, null);
        plano.Version++;
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.Ok(new { version = plano.Version });
    }
}