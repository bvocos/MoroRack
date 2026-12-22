using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Modulos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Api.Tests;

public sealed class SistemaTests
{
    private const string BaseApagada = "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2";

    private static WebApplicationFactory<Program> Api(string conexion) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", conexion));

    [Fact]
    public async Task Health_responde_aunque_la_base_este_caida()
    {
        await using var api = Api(BaseApagada);
        var cliente = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("/api/health")).StatusCode);
        var estado = await cliente.GetFromJsonAsync<JsonElement>("/api/sistema/estado");
        Assert.False(estado.GetProperty("baseDeDatos").GetBoolean());
    }

    [Fact]
    public async Task Estado_informa_la_base_conectada()
    {
        var conexion = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION");
        if (string.IsNullOrWhiteSpace(conexion))
        {
            Assert.True(Environment.GetEnvironmentVariable("CI") is null, "En CI falta TEST_SQL_CONNECTION.");
            return;
        }
        await using var api = Api(conexion);
        var estado = await api.CreateClient().GetFromJsonAsync<JsonElement>("/api/sistema/estado");
        Assert.True(estado.GetProperty("baseDeDatos").GetBoolean());
    }

    [Fact]
    public async Task Modulos_salen_ordenados_y_una_ruta_inexistente_es_404()
    {
        await using var api = Api(BaseApagada);
        var cliente = api.CreateClient();
        var modulos = await cliente.GetFromJsonAsync<JsonElement[]>("/api/sistema/modulos");
        Assert.Equal("sistema", modulos![0].GetProperty("clave").GetString());
        Assert.Equal("Disponible", modulos[0].GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetAsync("/api/no-existe")).StatusCode);
    }

    [Fact]
    public void Las_claves_de_modulo_no_se_repiten()
    {
        var claves = CatalogoModulos.Fichas.Select(f => f.Clave).ToList();
        Assert.Equal(claves.Count, claves.Distinct().Count());
    }

    [Fact]
    public void DATABASE_URL_se_convierte_a_cadena_de_conexion()
    {
        var conexion = new Npgsql.NpgsqlConnectionStringBuilder(ConexionBase.DesdeUrl("postgresql://moro:cl%40ve@db.interna:6543/mororack"));
        Assert.Equal(("db.interna", 6543, "mororack", "moro", "cl@ve"),
            (conexion.Host, conexion.Port, conexion.Database, conexion.Username, conexion.Password));
    }
}
