using Api.Features.Productos.Dux;
using Api.Shared.Database;
using Api.Shared.Modulos;
using Api.Shared.Permisos;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Productos;

public sealed class ModuloProductos : IModulo
{
    public FichaModulo Ficha { get; } = new("productos", "Productos desde Dux", "Nombre, talle, color, código de barras y stock, leídos de Dux.", 2, EstadoModulo.Disponible);

    public IReadOnlyList<AccionPermiso> Permisos { get; } =
    [
        new("ver", "Ver productos y stock", Perfiles.Encargado, Perfiles.Recepcion, Perfiles.Armador, Perfiles.Embalador, Perfiles.Consulta),
        new("sincronizar", "Actualizar desde Dux en el momento", Perfiles.Encargado),
    ];

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.AddSingleton(TimeProvider.System);
        servicios.AddSingleton<EsperaDux>();
        servicios.AddSingleton<TokenDux>();
        servicios.AddHttpClient<DuxCliente>(c =>
        {
            // Dux:UrlBase sólo lo cambian las pruebas de pantalla, para usar un Dux falso.
            c.BaseAddress = new Uri(configuracion["Dux:UrlBase"] ?? DuxCliente.UrlBasePorDefecto);
            c.Timeout = TimeSpan.FromSeconds(30);
        });
        servicios.AddSingleton<ServicioDux>();
        servicios.AddHostedService(sp => sp.GetRequiredService<ServicioDux>());
    }

    public void Mapear(IEndpointRouteBuilder rutas)
    {
        rutas.MapGet("/api/productos", Listar).WithTags("Productos").RequerirPermiso("productos.ver");
        ConexionDuxEndpoints.Mapear(rutas);
        AjustesDux.Mapear(rutas);
    }

    /// <summary>
    /// Si lo buscado es exactamente un código (escaneado o escrito), devuelve sólo eso, tenga o no stock. Si no, los que
    /// contienen todas las palabras. Con <paramref name="sinBarras"/>, sólo los que no tienen código de barras, para completarlos
    /// en Dux; siempre dice cuántos con stock no lo tienen.
    /// </summary>
    private static async Task<IResult> Listar(string? buscar, bool? conStock, bool? sinBarras, int? pagina, AppDbContext db, CancellationToken ct)
    {
        const int porPagina = 50;
        var articulos = db.Articulos.AsNoTracking().Where(a => a.Activo);
        var texto = buscar?.Trim() ?? "";
        if (texto.Length > 200) texto = texto[..200];
        var consulta = articulos;
        var exacto = false;
        if (texto.Length > 0)
        {
            consulta = articulos.Where(a => a.Codigo == texto || a.CodigosBarra.Contains(texto));
            exacto = await consulta.AnyAsync(ct);
            if (!exacto)
            {
                consulta = articulos;
                foreach (var palabra in SincronizadorDux.Normalizar(texto).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                    consulta = consulta.Where(a => a.Busqueda.Contains(palabra));
            }
        }
        if (conStock == true && !exacto) consulta = consulta.Where(a => a.Stock > 0);
        if (sinBarras == true) consulta = consulta.Where(a => a.CodigosBarra.Count == 0);
        var sinBarrasConStock = await articulos.CountAsync(a => a.Stock > 0 && a.CodigosBarra.Count == 0, ct);
        var total = await consulta.CountAsync(ct);
        var lista = await consulta.OrderBy(a => a.Nombre).ThenBy(a => a.Codigo).ThenBy(a => a.Color).ThenBy(a => a.IdDetalle)
            .Skip((Math.Clamp(pagina ?? 1, 1, 100_000) - 1) * porPagina).Take(porPagina)
            .ToListAsync(ct);
        // Lo del local se muestra como «Local: 4 (según Dux)»: se calcula con lo pagado sin retirar y lo ubicado.
        var locales = await Stock.Existencias.De(db, lista.Where(a => a.EnLocal), ct);
        return Results.Ok(new
        {
            total, porPagina, exacto, sinBarrasConStock,
            articulos = lista.Select(a => new { a.Id, a.Codigo, a.Nombre, a.Talle, a.Color, a.CodigosBarra, a.Stock, a.EnLocal, local = locales.GetValueOrDefault(a.Id)?.DatosLocal() }),
        });
    }
}
