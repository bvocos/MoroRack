using System.Net;
using System.Net.Http.Json;

namespace Api.Tests;

/// <summary>
/// El límite de intentos de entrada es por IP, y detrás de Railway la IP del cliente llega en X-Real-IP. X-Forwarded-For
/// trae al final la IP de un proxy interno que comparten muchos clientes, y al principio lo que el cliente quiera.
/// </summary>
public sealed class IpRealTests : IAsyncLifetime
{
    private readonly BasePrueba datos = new();
    public Task InitializeAsync() => datos.InitializeAsync();
    public Task DisposeAsync() => datos.DisposeAsync();

    private static async Task<HttpStatusCode> Entrar(HttpClient c, string? ipReal, string? reenviadoPor = null)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Post, "/api/sesion/entrar")
        {
            Content = JsonContent.Create(new { usuario = "nadie", password = "no-es-esta-1" }),
        };
        if (ipReal is not null) pedido.Headers.Add("X-Real-IP", ipReal);
        if (reenviadoPor is not null) pedido.Headers.Add("X-Forwarded-For", reenviadoPor);
        return (await c.SendAsync(pedido)).StatusCode;
    }

    [Fact]
    public async Task El_limite_de_intentos_cuenta_por_la_IP_de_X_Real_IP_y_no_por_X_Forwarded_For()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion);
        var c = api.CreateClient();
        // Mismo cliente, con un X-Forwarded-For distinto cada vez: cuenta igual.
        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await Entrar(c, "203.0.113.7", $"10.0.{i}.1, 100.64.0.{i % 3}"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Entrar(c, "203.0.113.7", "10.9.9.9"));
        // Otra persona, detrás del mismo proxy, puede entrar.
        Assert.Equal(HttpStatusCode.Unauthorized, await Entrar(c, "198.51.100.20", "10.0.0.1, 100.64.0.1"));
    }
}
