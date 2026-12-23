using System.Text.Json;
using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Database;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Pedidos;

/// <summary>
/// Lo que manda Tienda Nube. Se verifica la firma sobre el cuerpo tal cual llegó (en tiempo constante), se anota el aviso
/// y se responde enseguida (Tienda Nube espera menos de 3 segundos): el pedido se lee después, de la API.
/// </summary>
public static class WebhooksTiendaNube
{
    public const int LargoMaximo = 64 * 1024;

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/tiendanube").WithTags("Tienda Nube").AllowAnonymous();
        grupo.MapPost("/webhooks", (HttpContext h, AppDbContext db, SecretosTiendaNube s, ServicioTiendaNube v, CancellationToken ct) => Recibir(h, db, s, v, null, ct));
        // Los de privacidad que exige Tienda Nube: se cargan en el portal de socios. No traen «event»: lo dice la dirección.
        grupo.MapPost("/privacidad/tienda", (HttpContext h, AppDbContext db, SecretosTiendaNube s, ServicioTiendaNube v, CancellationToken ct) => Recibir(h, db, s, v, "store/redact", ct));
        grupo.MapPost("/privacidad/clientes", (HttpContext h, AppDbContext db, SecretosTiendaNube s, ServicioTiendaNube v, CancellationToken ct) => Recibir(h, db, s, v, "customers/redact", ct));
        grupo.MapPost("/privacidad/datos", (HttpContext h, AppDbContext db, SecretosTiendaNube s, ServicioTiendaNube v, CancellationToken ct) => Recibir(h, db, s, v, "customers/data_request", ct));
    }

    private static async Task<IResult> Recibir(HttpContext http, AppDbContext db, SecretosTiendaNube secretos, ServicioTiendaNube servicio, string? evento,
        CancellationToken ct)
    {
        if (http.Request.ContentLength is > LargoMaximo) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var memoria = new MemoryStream();
        var buffer = new byte[8192];
        int leidos;
        while ((leidos = await http.Request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (memoria.Length + leidos > LargoMaximo) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            memoria.Write(buffer, 0, leidos);
        }
        var cuerpo = memoria.ToArray();

        var conexion = await db.ConexionesTiendaNube.AsNoTracking().SingleOrDefaultAsync(ct);
        // Con una aplicación a medida no se dan de alta webhooks: nada de lo que llegue se toma en cuenta.
        if (conexion?.Modo == ModoConexionTiendaNube.AMedida || secretos.Secreto(conexion) is not { } secreto) return Results.Unauthorized();
        if (!FirmaTiendaNube.Valida(cuerpo, http.Request.Headers[FirmaTiendaNube.Encabezado].ToString(), secreto)) return Results.Unauthorized();

        JsonElement datos;
        try { datos = JsonDocument.Parse(cuerpo).RootElement.Clone(); }
        catch (JsonException) { return Results.BadRequest(); }
        if (datos.ValueKind != JsonValueKind.Object) return Results.BadRequest();
        // De otra tienda: se acepta para que no se reintente, pero no se hace nada.
        if (LectorTiendaNube.Numero(datos, "store_id") is { } tienda && conexion!.IdTienda is { } nuestra && tienda != nuestra) return Results.Ok();
        evento ??= LectorTiendaNube.Texto(datos, "event");
        if (string.IsNullOrEmpty(evento) || evento.Length > 100) return Results.BadRequest();

        // De los de privacidad se guardan sólo los Id de pedidos: nunca el correo, el teléfono ni el documento del cliente.
        string? pedidos = null;
        foreach (var campo in new[] { "orders_to_redact", "orders_requested" })
            if (datos.TryGetProperty(campo, out var lista) && lista.ValueKind == JsonValueKind.Array)
                pedidos = JsonSerializer.Serialize(lista.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var n) ? n
                    : long.TryParse(e.ToString(), out var m) ? m : (long?)null).OfType<long>().ToList());
        db.AvisosTiendaNube.Add(new AvisoTiendaNube
        {
            Evento = evento, IdRecurso = LectorTiendaNube.Numero(datos, "id"), RecibidoEn = DateTimeOffset.UtcNow, PedidosJson = pedidos,
        });
        await db.SaveChangesAsync(ct);
        servicio.Despertar();
        return Results.Ok();
    }
}
