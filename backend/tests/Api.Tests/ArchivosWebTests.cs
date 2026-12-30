using System.Net;

namespace Api.Tests;

/// <summary>
/// La caché de la web, para que una versión nueva no deje pantallas rotas: index.html siempre se revisa con el servidor,
/// lo de /assets (con código en el nombre) se guarda mucho tiempo y un archivo viejo que ya no existe da 404.
/// </summary>
public sealed class ArchivosWebTests : IAsyncLifetime
{
    private readonly string raiz = Path.Combine(Path.GetTempPath(), "mororack-web-" + Guid.NewGuid().ToString("N"));
    private ApiPrueba api = null!;
    private HttpClient cliente = null!;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(raiz, "assets"));
        File.WriteAllText(Path.Combine(raiz, "index.html"), "<!doctype html><title>MoroRack</title><script type=\"module\" src=\"/assets/index-AbC123.js\"></script>");
        File.WriteAllText(Path.Combine(raiz, "assets", "index-AbC123.js"), "export {}");
        File.WriteAllText(Path.Combine(raiz, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        // Sin base: estas respuestas no la usan.
        api = new ApiPrueba("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2", migrar: false, raizWeb: raiz);
        cliente = api.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await api.DisposeAsync();
        Directory.Delete(raiz, true);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/tienda-nube")]
    [InlineData("/pedidos/123")]
    public async Task La_pagina_se_revisa_siempre_con_el_servidor(string ruta)
    {
        var r = await cliente.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("<title>MoroRack</title>", await r.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", r.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Los_archivos_con_codigo_se_guardan_mucho_tiempo()
    {
        var r = await cliente.GetAsync("/assets/index-AbC123.js");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(r.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromDays(365), r.Headers.CacheControl?.MaxAge);
        Assert.Contains("immutable", r.Headers.CacheControl!.Extensions.Select(e => e.Name));
        // Lo que no lleva código en el nombre se revisa, como la página.
        Assert.Equal("no-cache", (await cliente.GetAsync("/favicon.svg")).Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/assets/TiendaNubeView-Viejo99.js")]
    [InlineData("/assets/index-Viejo99.css")]
    [InlineData("/assets/sin-extension")]
    [InlineData("/assets/carpeta/vieja.js")]
    public async Task Un_archivo_viejo_que_ya_no_existe_da_404_y_no_la_pagina(string ruta)
    {
        var r = await cliente.GetAsync(ruta);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.DoesNotContain("MoroRack", await r.Content.ReadAsStringAsync());
    }
}
