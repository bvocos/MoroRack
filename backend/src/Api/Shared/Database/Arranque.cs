using Api.Shared.Permisos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Shared.Database;

public static class Arranque
{
    /// <summary>
    /// Aplica las migraciones y, si no hay ningún usuario, crea «admin» con la contraseña de <c>Admin:PasswordInicial</c>
    /// (<c>Admin__PasswordInicial</c> como variable de entorno). Hay que reemplazarla al entrar por primera vez.
    /// </summary>
    public static async Task PrepararBase(WebApplication app)
    {
        if (!app.Configuration.GetValue("Base:MigrarAlIniciar", true)) return;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        if (await db.Usuarios.AnyAsync()) return;

        var password = app.Configuration["Admin:PasswordInicial"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
        {
            app.Logger.LogError("No hay usuarios y nadie puede entrar: definí Admin__PasswordInicial (8 caracteres o más) y volvé a iniciar la API.");
            return;
        }
        var admin = new Usuario { Nombre = "Administrador", NombreUsuario = "admin", Perfil = Perfiles.Administrador };
        admin.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher<Usuario>>().HashPassword(admin, password);
        db.Add(admin);
        await db.SaveChangesAsync();
        app.Logger.LogInformation("Se creó el usuario «admin».");
    }
}
