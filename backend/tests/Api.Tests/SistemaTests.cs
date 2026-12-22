using System.Net;
using Api.Shared.Database;
using Api.Shared.Modulos;

namespace Api.Tests;

public sealed class SistemaTests
{
    [Fact]
    public async Task Health_responde_sin_sesion_aunque_la_base_este_caida()
    {
        await using var api = new ApiPrueba("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2", migrar: false);
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync("/api/health")).StatusCode);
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
