using System.Security.Cryptography;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace Api.Features.Deposito;

/// <summary>
/// La imagen del croquis. Llega como cuerpo del pedido (sin formulario), se reconoce por su contenido y se sirve sólo con
/// sesión. Cambiarla no sube la versión del plano: es otra cosa que se edita.
/// </summary>
public static class CroquisEndpoints
{
    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapGet("/croquis", Ver).RequerirPermiso("deposito.ver");
        grupo.MapPut("/croquis", Subir).RequerirPermiso("deposito.editar");
        grupo.MapDelete("/croquis", Quitar).RequerirPermiso("deposito.editar");
    }

    private static async Task<IResult> Ver(HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var plano = await db.Planos.AsNoTracking().SingleOrDefaultAsync(ct);
        var imagen = await db.CroquisImagenes.AsNoTracking().SingleOrDefaultAsync(ct);
        if (plano?.CroquisHuella is null || imagen is null) return Results.NotFound();
        http.Response.Headers.CacheControl = "private, no-cache";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(imagen.Datos, imagen.Tipo, entityTag: new EntityTagHeaderValue($"\"{plano.CroquisHuella}\""));
    }

    private static IResult Invalido(string mensaje) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { ["croquis"] = [mensaje] });

    private static async Task<IResult> Subir(HttpRequest pedido, AppDbContext db, CancellationToken ct)
    {
        const string demasiado = "La imagen pesa más de 10 MB. Exportala con menos resolución o como JPG.";
        if (pedido.ContentLength > FormatoImagen.MaximoBytes) return Results.Problem(statusCode: 413, title: demasiado);
        var plano = await db.Planos.SingleOrDefaultAsync(ct);
        if (plano is null) return Results.Problem(statusCode: 409, title: "Primero guardá el plano con sus medidas; después se sube el croquis.");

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

        var imagen = await db.CroquisImagenes.SingleOrDefaultAsync(ct);
        if (imagen is null) db.Add(imagen = new CroquisImagen());
        (imagen.Tipo, imagen.Datos, imagen.SubidaEn) = (formato.Tipo, datos, DateTimeOffset.UtcNow);
        plano.CroquisTipo = formato.Tipo;
        (plano.CroquisAnchoPx, plano.CroquisAltoPx) = (formato.AnchoPx, formato.AltoPx);
        plano.CroquisHuella = Convert.ToHexStringLower(SHA256.HashData(datos))[..16];
        // Una imagen nueva entra entera en el plano, desde la esquina; después se fija la escala con una medida real.
        plano.CroquisEscala = Math.Min(plano.Ancho / formato.AnchoPx, plano.Largo / formato.AltoPx);
        (plano.CroquisX, plano.CroquisY) = (0, 0);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            tipo = formato.Tipo, formato.AnchoPx, formato.AltoPx, huella = plano.CroquisHuella,
            escala = plano.CroquisEscala, x = plano.CroquisX, y = plano.CroquisY,
        });
    }

    private static async Task<IResult> Quitar(AppDbContext db, CancellationToken ct)
    {
        var plano = await db.Planos.SingleOrDefaultAsync(ct);
        if (plano is null) return Results.NoContent();
        await db.CroquisImagenes.Where(i => i.Id == Plano.IdUnico).ExecuteDeleteAsync(ct);
        (plano.CroquisTipo, plano.CroquisAnchoPx, plano.CroquisAltoPx, plano.CroquisHuella) = (null, null, null, null);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
