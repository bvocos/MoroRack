using System.Globalization;
using System.Text.Json;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

public sealed record PedidoToken(string? IdTienda, string? Token);
public sealed record TiendaProbada(long IdTienda, string Nombre, string? Direccion);

/// <summary>
/// La conexión con una «aplicación a medida», creada en el administrador de la tienda: el número de tienda y un token directo.
/// No tiene lista de IP permitidas ni Client Secret, así que no hay webhooks: la fuente es la revisión cada 5 minutos.
/// Antes de guardar se prueba el token leyendo la tienda, un pedido y un producto. El token nunca vuelve por la API.
/// </summary>
public static class AplicacionAMedida
{
    public static readonly (string Alcance, string Texto)[] Permisos = [("read_orders", "lectura de pedidos"), ("read_products", "lectura de productos")];

    public static void Mapear(RouteGroupBuilder grupo)
    {
        grupo.MapPost("/token/probar", Probar).SoloAdministrador();
        grupo.MapPut("/token", Guardar).SoloAdministrador();
    }

    /// <summary>Lo que se pudo probar, o el problema que se muestra tal cual en la pantalla.</summary>
    private sealed record Prueba(TiendaProbada? Tienda, string? Token, IResult? Problema);

    private static IResult Problema(int estado, string titulo, object? extra = null) =>
        Results.Problem(statusCode: estado, title: titulo, extensions: extra is null ? null : new Dictionary<string, object?> { ["faltan"] = extra });

    private static IResult Invalido(string campo, string mensaje) => Results.ValidationProblem(new Dictionary<string, string[]> { [campo] = [mensaje] });

    private static async Task<Prueba> ProbarToken(PedidoToken p, AppDbContext db, ClienteTiendaNube cliente, CancellationToken ct)
    {
        var numero = p.IdTienda?.Trim() ?? "";
        if (numero.Length is 0 or > 18 || !numero.All(char.IsAsciiDigit) || !long.TryParse(numero, CultureInfo.InvariantCulture, out var tienda) || tienda <= 0)
            return new(null, null, Invalido("idTienda", "El número de tienda son sólo dígitos: es el que da Tienda Nube junto con el token."));
        var token = p.Token?.Trim() ?? "";
        if (token.Length is < SecretosTiendaNube.LargoMinimo or > SecretosTiendaNube.LargoMaximo || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return new(null, null, Invalido("token", "Ese texto no parece un token de acceso. Copialo completo y sin espacios."));

        JsonElement datos;
        try { datos = await cliente.Tienda(tienda, token, ct); }
        catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoAutorizado)
        {
            return new(null, null, Problema(422,
                $"Tienda Nube rechazó el token para la tienda {tienda}: es inválido, lo revocaron o es de otra tienda. Revisá el número y cargá un token nuevo."));
        }
        catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoEncontrado)
        {
            return new(null, null, Problema(422, $"Tienda Nube no encontró la tienda {tienda}. Revisá el número."));
        }
        catch (TiendaNubeException ex) { return new(null, null, Problema(502, ex.Message)); }

        // El token sirve para una tienda: si dice otra, no se sigue.
        if (LectorTiendaNube.Numero(datos, "id") is { } id && id != tienda)
            return new(null, null, Problema(422, $"Ese token es de la tienda {id}, no de la {tienda}. Revisá el número."));
        var probada = new TiendaProbada(tienda, Nombre(datos) ?? $"Tienda {tienda}",
            LectorTiendaNube.Texto(datos, "url_with_protocol") ?? LectorTiendaNube.Texto(datos, "original_domain"));

        var faltan = new List<(string Alcance, string Texto)>();
        foreach (var (alcance, texto) in Permisos)
        {
            try { _ = alcance == "read_orders" ? await cliente.UnPedido(tienda, token, ct) : await cliente.UnProducto(tienda, token, ct); }
            catch (TiendaNubeException ex) when (ex.Tipo is TipoErrorTiendaNube.SinPermiso or TipoErrorTiendaNube.NoAutorizado)
            {
                faltan.Add((alcance, texto));
            }
            // Una tienda sin pedidos o sin productos todavía: el permiso está.
            catch (TiendaNubeException ex) when (ex.Tipo == TipoErrorTiendaNube.NoEncontrado) { }
            catch (TiendaNubeException ex) { return new(null, null, Problema(502, ex.Message)); }
        }
        if (faltan.Count > 0)
        {
            var nombres = string.Join(" y ", faltan.Select(x => $"«{x.Texto}» ({x.Alcance})"));
            return new(null, null, Problema(422,
                $"El token es de {probada.Nombre}, pero le falta el permiso {nombres}. Agregalo en la aplicación a medida y generá un token nuevo.", faltan.Select(x => new { alcance = x.Alcance, texto = x.Texto }).ToList()));
        }

        // Otra tienda que la conectada: lo leído de una no se mezcla con la otra.
        var c = await db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        if (c?.IdTienda is { } conectada && conectada != tienda)
            return new(null, null, Problema(409,
                $"Ese token es de {probada.Nombre} (tienda {tienda}), pero MoroRack está conectado a {c.NombreTienda ?? "la tienda"} {conectada}. No se guardó nada."));
        return new(probada, token, null);
    }

    /// <summary>El nombre viene por idioma (<c>{"es": "…"}</c>); en las tiendas viejas, como texto.</summary>
    public static string? Nombre(JsonElement tienda)
    {
        if (!tienda.TryGetProperty("name", out var n)) return null;
        if (n.ValueKind == JsonValueKind.String) return n.GetString() is { Length: > 0 } s ? Recortar(s) : null;
        if (n.ValueKind != JsonValueKind.Object) return null;
        foreach (var idioma in new[] { "es", "pt", "en" })
            if (n.TryGetProperty(idioma, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return Recortar(s);
        return n.EnumerateObject().Select(x => x.Value).Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()).FirstOrDefault(s => !string.IsNullOrEmpty(s)) is { } otro
            ? Recortar(otro) : null;
    }

    private static string Recortar(string s) => s.Length > 120 ? s[..120] : s;

    private static async Task<IResult> Probar(PedidoToken p, AppDbContext db, ClienteTiendaNube cliente, CancellationToken ct)
    {
        var prueba = await ProbarToken(p, db, cliente, ct);
        return prueba.Problema ?? Results.Ok(prueba.Tienda);
    }

    /// <summary>
    /// Vuelve a probar y guarda el token cifrado. Con la misma tienda y un token cargado es un reemplazo: quedan los pedidos, las
    /// elecciones, la revisión, el diagnóstico y la lectura como estaban. Si no, es una conexión nueva: diagnóstico y después activar.
    /// </summary>
    private static async Task<IResult> Guardar(PedidoToken p, AppDbContext db, SecretosTiendaNube secretos, ClienteTiendaNube cliente,
        ServicioTiendaNube servicio, CancellationToken ct)
    {
        var prueba = await ProbarToken(p, db, cliente, ct);
        if (prueba.Problema is not null) return prueba.Problema;
        var (tienda, token) = (prueba.Tienda!, prueba.Token!);
        var c = await db.ConexionesTiendaNube.SingleOrDefaultAsync(ct);
        if (c is null) db.Add(c = new ConexionTiendaNube { Id = ConexionTiendaNube.IdUnico });
        var reemplazo = c.IdTienda == tienda.IdTienda && c.TokenCifrado is not null;
        secretos.GuardarToken(c, token);
        (c.Modo, c.IdTienda, c.NombreTienda, c.Alcances) = (ModoConexionTiendaNube.AMedida, tienda.IdTienda, tienda.Nombre, string.Join(",", Permisos.Select(x => x.Alcance)));
        if (!reemplazo) (c.ConectadaEn, c.Activa) = (DateTimeOffset.UtcNow, false);
        await db.SaveChangesAsync(ct);
        if (c.Activa) servicio.Despertar();
        return Results.Ok(new { tienda.IdTienda, tienda.Nombre, reemplazo, c.Activa });
    }
}
