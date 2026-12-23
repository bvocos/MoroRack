using Api.Shared.Modulos;
using Api.Shared.Permisos;

namespace Api.Features.Stock;

/// <summary>Stock por ubicación: qué hay en cada lugar, y guardar, mover y retirar con la pistola.</summary>
public sealed class ModuloStock : IModulo
{
    public FichaModulo Ficha { get; } = new("stock", "Stock por ubicación", "Qué hay en cada lugar; guardar, mover y retirar con la pistola.", 4, EstadoModulo.Disponible);

    public IReadOnlyList<AccionPermiso> Permisos { get; } =
    [
        new("ver", "Ver qué hay en cada ubicación y dónde está cada producto", Perfiles.Encargado, Perfiles.Recepcion, Perfiles.Armador, Perfiles.Embalador, Perfiles.Consulta),
        new("mover", "Guardar, mover y retirar mercadería", Perfiles.Encargado, Perfiles.Recepcion, Perfiles.Armador),
        new("mezclar", "Guardar un artículo en una gaveta que ya tiene otro", Perfiles.Encargado),
        new("configurar", "Ubicación fija y «no se guarda en el depósito»", Perfiles.Encargado),
    ];

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion) { }

    public void Mapear(IEndpointRouteBuilder rutas) => StockEndpoints.Mapear(rutas.MapGroup("/api/stock").WithTags("Stock"));
}
