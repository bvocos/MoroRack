namespace Api.Shared.Permisos;

public sealed record Perfil(string Clave, string Nombre, string Descripcion);

/// <summary>
/// Puestos del depósito. Cada módulo dice qué acciones trae cada perfil (<see cref="AccionPermiso"/>), así que al instalar
/// un módulo nuevo los usuarios reciben solos los permisos que le tocan a su perfil.
/// </summary>
public static class Perfiles
{
    public const string Administrador = "administrador";
    public const string Encargado = "encargado";
    public const string Recepcion = "recepcion";
    public const string Armador = "armador";
    public const string Embalador = "embalador";
    public const string Consulta = "consulta";

    public static readonly IReadOnlyList<Perfil> Todos =
    [
        new(Administrador, "Administrador", "Puede todo, incluso crear usuarios y cambiar permisos."),
        new(Encargado, "Encargado", "Dirige el depósito: ubicaciones, pedidos, recepción y conteos."),
        new(Recepcion, "Recepción", "Recibe la mercadería, la etiqueta y la guarda."),
        new(Armador, "Armador", "Junta los productos de cada pedido."),
        new(Embalador, "Embalador", "Controla lo que se armó y cierra el paquete."),
        new(Consulta, "Consulta", "Mira y no cambia nada."),
    ];

    public static bool Existe(string? clave) => Todos.Any(p => p.Clave == clave);
}
