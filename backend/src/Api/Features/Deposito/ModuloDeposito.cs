using Api.Shared.Modulos;
using Api.Shared.Permisos;

namespace Api.Features.Deposito;

/// <summary>Plano del depósito: croquis, sectores, estanterías, zonas y las ubicaciones con código que salen de ellos.</summary>
public sealed class ModuloDeposito : IModulo
{
    public FichaModulo Ficha { get; } = new("deposito", "Plano del depósito", "Croquis, estanterías, ubicaciones con código, vista 3D y etiquetas.", 3, EstadoModulo.Disponible);

    public IReadOnlyList<AccionPermiso> Permisos { get; } =
    [
        new("ver", "Ver el plano, la vista 3D y las ubicaciones", Perfiles.Encargado, Perfiles.Recepcion, Perfiles.Armador, Perfiles.Embalador, Perfiles.Consulta),
        new("editar", "Dibujar el plano y cambiar estanterías", Perfiles.Encargado),
        new("etiquetas", "Imprimir etiquetas de ubicación", Perfiles.Encargado, Perfiles.Recepcion),
    ];

    public void Registrar(IServiceCollection servicios, IConfiguration configuracion) { }

    public void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/deposito").WithTags("Depósito");
        PlanoEndpoints.Mapear(grupo);
        OcupacionEndpoints.Mapear(grupo);
        CroquisEndpoints.Mapear(grupo);
        EtiquetasEndpoints.Mapear(grupo);
    }
}
