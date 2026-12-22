using System.Text.Json;
using Api.Shared.Modulos;

namespace Api.Shared.Permisos;

/// <summary>Una acción que se puede permitir dentro de un módulo y los perfiles que la traen de entrada.</summary>
public sealed record AccionPermiso(string Clave, string Nombre, params string[] Perfiles);

/// <summary>Todos los permisos («modulo.accion»), armados con lo que declara cada módulo instalado.</summary>
public static class CatalogoPermisos
{
    private static readonly Dictionary<string, AccionPermiso> Acciones = CatalogoModulos.Instalados
        .SelectMany(m => m.Permisos.Select(a => (Permiso: $"{m.Ficha.Clave}.{a.Clave}", Accion: a)))
        .ToDictionary(x => x.Permiso, x => x.Accion);

    public static bool Existe(string permiso) => Acciones.ContainsKey(permiso);

    public static IReadOnlyList<string> DelPerfil(string perfil) =>
        Acciones.Where(a => perfil == Perfiles.Administrador || a.Value.Perfiles.Contains(perfil)).Select(a => a.Key).ToList();

    /// <summary>
    /// Los del perfil, con los ajustes de la persona encima (true agrega, false quita). El Administrador no se ajusta.
    /// Un ajuste de un permiso que ya no existe se ignora.
    /// </summary>
    public static IReadOnlyList<string> Efectivos(string perfil, IReadOnlyDictionary<string, bool> ajustes)
    {
        var permisos = DelPerfil(perfil).ToHashSet();
        if (perfil == Perfiles.Administrador) return permisos.Order().ToList();
        foreach (var (permiso, permitido) in ajustes)
            if (!permitido) permisos.Remove(permiso);
            else if (Existe(permiso)) permisos.Add(permiso);
        return permisos.Order().ToList();
    }

    public static Dictionary<string, bool> LeerAjustes(string json) => JsonSerializer.Deserialize<Dictionary<string, bool>>(json) ?? [];

    /// <summary>Lo que necesita el panel para editar usuarios.</summary>
    public static object Opciones() => new
    {
        perfiles = Perfiles.Todos.Select(p => new { p.Clave, p.Nombre, p.Descripcion, permisos = DelPerfil(p.Clave) }),
        modulos = CatalogoModulos.Instalados.Where(m => m.Permisos.Count > 0).Select(m => new
        {
            m.Ficha.Clave, m.Ficha.Nombre,
            acciones = m.Permisos.Select(a => new { permiso = $"{m.Ficha.Clave}.{a.Clave}", a.Nombre }),
        }),
    };
}
