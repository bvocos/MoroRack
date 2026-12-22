namespace Api.Shared.Database;

public abstract class Entidad
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    /// <summary>Cómo se nombra en la auditoría. No se guarda en la tabla.</summary>
    public virtual string Etiqueta => "";
}

public sealed class Usuario : Entidad
{
    public string Nombre { get; set; } = "";
    /// <summary>Con el que entra. Único, sin distinguir mayúsculas.</summary>
    public string NombreUsuario { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Perfil { get; set; } = "";
    /// <summary>Permisos agregados (true) o quitados (false) a esta persona respecto de su perfil.</summary>
    public string AjustesJson { get; set; } = "{}";
    public bool Activo { get; set; } = true;
    public bool DebeCambiarPassword { get; set; } = true;
    public int IntentosFallidos { get; set; }
    public DateTimeOffset? BloqueadoHasta { get; set; }
    /// <summary>Viaja en la cookie. Se renueva al cambiar la contraseña o desactivar: las sesiones abiertas dejan de valer.</summary>
    public string SelloSeguridad { get; set; } = NuevoSello();

    public override string Etiqueta => Nombre;

    public static string NuevoSello() => Guid.NewGuid().ToString("N");
}

/// <summary>Un cambio hecho por una persona: qué era antes y qué es ahora. No se edita ni se borra.</summary>
public sealed class RegistroAuditoria
{
    public long Id { get; set; }
    public DateTimeOffset FechaHora { get; set; }
    public Guid? UsuarioId { get; set; }
    public string Usuario { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Entidad { get; set; } = "";
    public string EntidadId { get; set; } = "";
    /// <summary>Cómo se llamaba lo que cambió (por ejemplo, el nombre de la persona).</summary>
    public string Descripcion { get; set; } = "";
    public string DetalleJson { get; set; } = "{}";
}
