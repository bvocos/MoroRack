using System.Security.Claims;
using System.Text.Json;
using Api.Shared.Database;
using Api.Shared.Permisos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Features.Usuarios;

/// <param name="Password">Provisoria: la persona la reemplaza al entrar. Vacía al editar = no cambia.</param>
/// <param name="Ajustes">Diferencias con el perfil: «modulo.accion» en true (agrega) o false (quita).</param>
public sealed record PedidoUsuario(string? Nombre, string? NombreUsuario, string? Password, string? Perfil, bool Activo, Dictionary<string, bool>? Ajustes);

/// <summary>
/// Alta y edición de usuarios, sólo para administradores. No se borran: se desactivan, para que la auditoría y los
/// movimientos del depósito siempre digan quién fue.
/// </summary>
public static class Usuarios
{
    private const long CerrojoAdministradores = 0x4D_4F_52_4F_41_44_4D; // "MOROADM"

    public static void Mapear(IEndpointRouteBuilder rutas)
    {
        var grupo = rutas.MapGroup("/api/usuarios").WithTags("Usuarios").SoloAdministrador();
        grupo.MapGet("/", Listar);
        grupo.MapGet("/opciones", () => Results.Ok(CatalogoPermisos.Opciones()));
        grupo.MapPost("/", Crear);
        grupo.MapPut("/{id:guid}", Editar);
    }

    private static async Task<IResult> Listar(AppDbContext db, CancellationToken ct)
    {
        var usuarios = await db.Usuarios.AsNoTracking().OrderByDescending(u => u.Activo).ThenBy(u => u.Nombre).ToListAsync(ct);
        return Results.Ok(usuarios.Select(u => new
        {
            u.Id, u.Nombre, u.NombreUsuario, u.Perfil, u.Activo, u.DebeCambiarPassword,
            bloqueado = u.BloqueadoHasta > DateTimeOffset.UtcNow, ajustes = CatalogoPermisos.LeerAjustes(u.AjustesJson),
        }));
    }

    private static Dictionary<string, string[]> Validar(PedidoUsuario p, bool alta)
    {
        var errores = new Dictionary<string, string[]>();
        if (p.Nombre?.Trim() is not { Length: > 0 and <= 100 }) errores["nombre"] = ["Escribí el nombre (hasta 100 caracteres)."];
        if (p.NombreUsuario?.Trim() is not { Length: >= 3 and <= 50 } u || u.Any(char.IsWhiteSpace))
            errores["nombreUsuario"] = ["El usuario tiene que tener entre 3 y 50 caracteres, sin espacios."];
        if ((alta || !string.IsNullOrEmpty(p.Password)) && Sesion.ErrorPassword(p.Password ?? "") is { } error) errores["password"] = [error];
        if (!Perfiles.Existe(p.Perfil)) errores["perfil"] = ["Elegí un perfil."];
        if (p.Ajustes?.Keys.FirstOrDefault(k => !CatalogoPermisos.Existe(k)) is { } desconocido) errores["ajustes"] = [$"No existe el permiso «{desconocido}»."];
        return errores;
    }

    /// <summary>Sólo lo que cambia algo respecto del perfil, siempre en el mismo orden.</summary>
    private static string Ajustes(PedidoUsuario p)
    {
        if (p.Perfil == Perfiles.Administrador) return "{}";
        var delPerfil = CatalogoPermisos.DelPerfil(p.Perfil!);
        return JsonSerializer.Serialize(new SortedDictionary<string, bool>(
            (p.Ajustes ?? []).Where(a => delPerfil.Contains(a.Key) != a.Value).ToDictionary(), StringComparer.Ordinal));
    }

    private static IResult Repetido() => Results.Problem(statusCode: 409, title: "Ya hay otra persona con ese usuario.");

    private static async Task<IResult> Crear(PedidoUsuario p, AppDbContext db, IPasswordHasher<Usuario> hasher, CancellationToken ct)
    {
        var errores = Validar(p, alta: true);
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        var nombreUsuario = p.NombreUsuario!.Trim();
        if (await db.Usuarios.AnyAsync(u => u.NombreUsuario == nombreUsuario, ct)) return Repetido();
        var usuario = new Usuario { Nombre = p.Nombre!.Trim(), NombreUsuario = nombreUsuario, Perfil = p.Perfil!, AjustesJson = Ajustes(p), Activo = p.Activo };
        usuario.PasswordHash = hasher.HashPassword(usuario, p.Password!);
        db.Add(usuario);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/usuarios/{usuario.Id}", new { usuario.Id });
    }

    private static async Task<IResult> Editar(Guid id, PedidoUsuario p, ClaimsPrincipal yo, AppDbContext db, IPasswordHasher<Usuario> hasher, CancellationToken ct)
    {
        var errores = Validar(p, alta: false);
        if (errores.Count > 0) return Results.ValidationProblem(errores);
        // De a una edición por vez: dos administradores que se quitan el perfil entre sí no pueden dejar el sistema sin ninguno.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({CerrojoAdministradores})", ct);
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (usuario is null) return Results.NotFound();
        var nombreUsuario = p.NombreUsuario!.Trim();
        if (await db.Usuarios.AnyAsync(u => u.Id != id && u.NombreUsuario == nombreUsuario, ct)) return Repetido();
        var dejaDeAdministrar = usuario is { Activo: true, Perfil: Perfiles.Administrador } && (!p.Activo || p.Perfil != Perfiles.Administrador);
        if (dejaDeAdministrar && yo.IdUsuario() == id)
            return Results.Problem(statusCode: 409, title: "No podés quitarte el acceso de administrador a vos mismo. Pedíselo a otro administrador.");
        if (dejaDeAdministrar && !await db.Usuarios.AnyAsync(u => u.Id != id && u.Activo && u.Perfil == Perfiles.Administrador, ct))
            return Results.Problem(statusCode: 409, title: "Tiene que quedar al menos un administrador activo.");

        if (usuario.Activo && !p.Activo) usuario.SelloSeguridad = Usuario.NuevoSello();
        usuario.Nombre = p.Nombre!.Trim();
        usuario.NombreUsuario = nombreUsuario;
        usuario.Perfil = p.Perfil!;
        // jsonb devuelve el texto con otro espaciado: se compara el contenido, para no auditar un cambio que no hubo.
        var ajustes = Ajustes(p);
        if (!CatalogoPermisos.LeerAjustes(usuario.AjustesJson).OrderBy(a => a.Key).SequenceEqual(CatalogoPermisos.LeerAjustes(ajustes).OrderBy(a => a.Key)))
            usuario.AjustesJson = ajustes;
        usuario.Activo = p.Activo;
        if (!string.IsNullOrEmpty(p.Password))
        {
            usuario.PasswordHash = hasher.HashPassword(usuario, p.Password);
            usuario.DebeCambiarPassword = true;
            usuario.IntentosFallidos = 0;
            usuario.BloqueadoHasta = null;
            usuario.SelloSeguridad = Usuario.NuevoSello();
        }
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return Results.NoContent();
    }
}
