using Api.Features.Pedidos.TiendaNube;
using Api.Shared.Modulos;
using Api.Shared.Permisos;

namespace Api.Features.Pedidos;

/// <summary>Pedidos pagados de Tienda Nube: qué falta preparar, dónde está cada producto, armar, controlar y despachar.</summary>
public sealed class ModuloPedidos : IModulo
{
    public FichaModulo Ficha { get; } = new("pedidos", "Pedidos de Tienda Nube", "Qué falta preparar, dónde está y control al embalar.", 5, EstadoModulo.Disponible);

    public IReadOnlyList<AccionPermiso> Permisos { get; } =
    [
        new("ver", "Ver los pedidos y dónde está cada producto", Perfiles.Encargado, Perfiles.Recepcion, Perfiles.Armador, Perfiles.Embalador, Perfiles.Consulta),
        new("armar", "Tomar un pedido y retirar sus productos del estante", Perfiles.Encargado, Perfiles.Armador),
        new("controlar", "Volver a escanear lo armado antes de embalar", Perfiles.Encargado, Perfiles.Embalador),
        new("resolvercontrol", "Confirmar manualmente y resolver incidencias de embalaje", Perfiles.Encargado),
        new("despachar", "Marcar un pedido controlado como despachado", Perfiles.Encargado, Perfiles.Embalador),
        new("cerrarsindescontar", "Cerrar sin descontar un pedido despachado en Tienda Nube del que falta registrar de dónde salió", Perfiles.Encargado),
        new("emparejar", "Elegir el artículo de un producto sin emparejar o de un kit, y soltar un pedido tomado", Perfiles.Encargado),
    ];

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion)
    {
        servicios.AddSingleton<EsperaTiendaNube>();
        servicios.AddSingleton<SecretosTiendaNube>();
        servicios.AddHttpClient<ClienteTiendaNube>(c =>
        {
            // TiendaNube:UrlApi sólo lo cambian las pruebas, para usar una Tienda Nube falsa.
            c.BaseAddress = new Uri(configuracion["TiendaNube:UrlApi"] ?? ClienteTiendaNube.UrlApiPorDefecto);
            c.Timeout = TimeSpan.FromSeconds(30);
        });
        servicios.AddScoped<ImportadorPedidos>();
        servicios.AddScoped<LecturaTiendaNube>();
        servicios.AddScoped<FotosTiendaNube>();
        servicios.AddSingleton<ServicioTiendaNube>();
        servicios.AddHostedService(sp => sp.GetRequiredService<ServicioTiendaNube>());
    }

    public void Mapear(IEndpointRouteBuilder rutas)
    {
        ConexionTiendaNubeEndpoints.Mapear(rutas);
        WebhooksTiendaNube.Mapear(rutas);
        PedidosEndpoints.Mapear(rutas);
        FotosTiendaNube.Mapear(rutas);
    }
}
