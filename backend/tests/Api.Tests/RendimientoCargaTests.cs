using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Shared.Database;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Api.Tests;

/// <summary>
/// La carga inicial con el tamaño de Empire: 21.000 artículos y un plano de 2.000 ubicaciones (100 racks de 5 × 4). Mide la
/// lista de lo que falta ubicar (con búsqueda, orden y páginas), el avance y el plano del selector, y deja los tiempos en la
/// salida de la prueba. Los límites son holgados: avisan de un salto, no de una variación de la máquina.
/// </summary>
public sealed class RendimientoCargaTests(ITestOutputHelper salida) : IAsyncLifetime
{
    private const int Articulos = 21_000, Racks = 100;
    private readonly BasePrueba datos = new();
    private ApiPrueba api = null!;
    private HttpClient admin = null!;

    public async Task InitializeAsync()
    {
        await datos.InitializeAsync();
        if (!datos.Disponible) return;
        api = new ApiPrueba(datos.Conexion);
        admin = await api.Sesion("admin");

        var version = (await admin.GetFromJsonAsync<JsonElement>("/api/deposito")).GetProperty("version").GetInt32();
        var estanterias = Enumerable.Range(0, Racks).Select(i => new
        {
            id = Guid.NewGuid(), pasillo = i / 10 + 1, numero = i % 10 + 1, x = 2 + (i % 10) * 2.5, y = 2 + (i / 10) * 3.0, rotacion = 0,
            ancho = 1.7, alto = 2, profundidad = 0.6, niveles = 5, posicionesPorNivel = 4, sectorId = (Guid?)null, mueble = (object?)null,
        });
        var plano = new
        {
            version, confirmarReimpresion = true,
            plano = new { nombre = "Depósito grande", ancho = 30, largo = 32, alto = 4, croquisEscala = 0.02, croquisX = 0, croquisY = 0, croquisOpacidad = 0.5 },
            sectores = Array.Empty<object>(), estanterias, zonas = Array.Empty<object>(),
        };
        var r = await admin.PutAsJsonAsync("/api/deposito", plano);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());

        await using var alcance = api.Services.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        var azar = new Random(7);
        string[] palabras = ["Paleta", "Zapatilla", "Bolso", "Grip", "Muñequera", "Pelotas", "Remera", "Short", "Medias", "Visera"];
        string[] colores = ["Negro", "Blanco", "Rojo", "Azul", "Verde"];
        for (var lote = 0; lote < Articulos; lote += 3_000)
        {
            for (var i = lote; i < Math.Min(Articulos, lote + 3_000); i++)
            {
                var nombre = $"{palabras[i % palabras.Length]} modelo {i / 10}";
                var color = colores[i % colores.Length];
                db.Articulos.Add(new Articulo
                {
                    Codigo = $"ART{i:00000}", IdDetalle = i, Nombre = nombre, Color = color, Talle = (i % 7).ToString(), CodigosBarra = [$"779{i:0000000000}"],
                    Stock = i % 50 == 0 ? null : azar.Next(-2, 30), Busqueda = $"art{i:00000} {nombre} {color}".ToLowerInvariant().Replace("ñ", "n"),
                    EnLocal = i % 40 == 0, NoSeGuarda = i % 97 == 0 && i % 40 != 0,
                });
            }
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }
    }

    public async Task DisposeAsync()
    {
        if (!datos.Disponible) return;
        await api.DisposeAsync();
        await datos.DisposeAsync();
    }

    /// <summary>La mediana de cinco pedidos, después de uno para calentar.</summary>
    private async Task<(double ms, JsonElement datos)> Medir(string ruta)
    {
        var json = await admin.GetFromJsonAsync<JsonElement>(ruta);
        var tiempos = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            var reloj = Stopwatch.StartNew();
            json = await admin.GetFromJsonAsync<JsonElement>(ruta);
            tiempos.Add(reloj.Elapsed.TotalMilliseconds);
        }
        tiempos.Sort();
        salida.WriteLine($"{ruta,-70} {tiempos[2],8:0.0} ms (mín {tiempos[0]:0.0}, máx {tiempos[^1]:0.0})");
        return (tiempos[2], json);
    }

    [Fact]
    public async Task La_lista_de_lo_que_falta_ubicar_y_el_plano_responden_rapido_con_21000_articulos_y_2000_ubicaciones()
    {
        if (!datos.Disponible) return;
        // Algo ya ubicado, para que la suma de movimientos tenga con qué trabajar.
        var plano = await admin.GetFromJsonAsync<JsonElement>("/api/stock/plano");
        var ubicaciones = plano.GetProperty("ubicaciones").EnumerateArray().Select(u => u.GetProperty("id").GetGuid()).ToList();
        Assert.Equal(Racks * 20, ubicaciones.Count);
        var primera = await admin.GetFromJsonAsync<JsonElement>("/api/stock/carga?lista=faltan&porPagina=100");
        foreach (var (a, i) in primera.GetProperty("articulos").EnumerateArray().Select((a, i) => (a, i)))
        {
            var r = await admin.PostAsJsonAsync("/api/stock/movimientos", new
            {
                articuloId = a.GetProperty("articulo").GetProperty("id").GetGuid(), cantidad = 1, haciaId = ubicaciones[i * 7 % ubicaciones.Count],
            });
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        }

        var (lista, datosLista) = await Medir("/api/stock/carga?lista=faltan&orden=falta&pagina=1&porPagina=20");
        Assert.True(datosLista.GetProperty("total").GetInt32() > 15_000);
        var (pagina, _) = await Medir("/api/stock/carga?lista=faltan&orden=nombre&pagina=500&porPagina=20");
        var (busqueda, datosBusqueda) = await Medir("/api/stock/carga?lista=todos&buscar=munequera%20negro&pagina=1&porPagina=20");
        Assert.True(datosBusqueda.GetProperty("total").GetInt32() > 0);
        var (avance, _) = await Medir("/api/stock/carga/avance");
        var (planoMs, _) = await Medir("/api/stock/plano");
        var (lugares, _) = await Medir($"/api/stock/lugares?estanteriaId={plano.GetProperty("ubicaciones")[0].GetProperty("estanteriaId").GetGuid()}");

        foreach (var ms in new[] { lista, pagina, busqueda, avance, planoMs, lugares }) Assert.True(ms < 3_000, $"Tardó {ms:0} ms.");
    }
}
