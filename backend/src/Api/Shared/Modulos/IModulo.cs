using Api.Shared.Permisos;

namespace Api.Shared.Modulos;

public enum EstadoModulo { Disponible, Planificado }

/// <summary>Lo que el panel muestra de un módulo.</summary>
public sealed record FichaModulo(string Clave, string Nombre, string Descripcion, int Fase, EstadoModulo Estado);

/// <summary>
/// Una funcionalidad de MoroRack. Cada módulo vive en <c>Features/{Nombre}</c>, declara sus permisos, registra sus servicios
/// y publica sus endpoints. Para sumar uno: se implementa esta interfaz y se agrega a <see cref="CatalogoModulos.Instalados"/>.
/// </summary>
public interface IModulo
{
    FichaModulo Ficha { get; }
    /// <summary>Acciones que se pueden permitir, con los perfiles que las traen de entrada. El Administrador siempre puede todo.</summary>
    IReadOnlyList<AccionPermiso> Permisos => [];
    void Registrar(IServiceCollection servicios, IConfiguration configuracion);
    void Mapear(IEndpointRouteBuilder rutas);
}
