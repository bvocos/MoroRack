using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Api.Shared.Permisos;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Shared.Database;

/// <summary>Base de MoroRack. El esquema se administra sólo con migraciones de EF Core.</summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, IHttpContextAccessor? contexto = null)
    : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<RegistroAuditoria> RegistrosAuditoria => Set<RegistroAuditoria>();
    public DbSet<Articulo> Articulos => Set<Articulo>();
    public DbSet<ConexionDux> ConexionesDux => Set<ConexionDux>();
    public DbSet<SincronizacionDux> SincronizacionesDux => Set<SincronizacionDux>();
    public DbSet<Plano> Planos => Set<Plano>();
    public DbSet<CroquisImagen> CroquisImagenes => Set<CroquisImagen>();
    public DbSet<Sector> Sectores => Set<Sector>();
    public DbSet<Estanteria> Estanterias => Set<Estanteria>();
    public DbSet<Zona> Zonas => Set<Zona>();
    public DbSet<Ubicacion> Ubicaciones => Set<Ubicacion>();
    public DbSet<Movimiento> Movimientos => Set<Movimiento>();
    /// <summary>Claves que firman la cookie de sesión: en la base, un despliegue no cierra las sesiones.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    // Sin escapar acentos: así se puede buscar «Recepción» en el detalle.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly HashSet<string> SinDetalle =
        [nameof(Usuario.PasswordHash), nameof(Usuario.SelloSeguridad), nameof(ConexionDux.TokenCifrado), nameof(Entidad.CreadoEn), nameof(Entidad.ModificadoEn), nameof(Entidad.Id)];

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // citext: comparaciones, búsquedas e índices únicos sin distinguir mayúsculas («Fabio» = «fabio»).
        c.Properties<string>().HaveColumnType("citext");
        c.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("citext");
        b.Entity<Usuario>(u =>
        {
            u.HasIndex(x => x.NombreUsuario).IsUnique();
            u.Property(x => x.PasswordHash).HasColumnType("text");
            u.Property(x => x.SelloSeguridad).HasColumnType("text");
            u.Property(x => x.Perfil).HasColumnType("text");
            u.Property(x => x.AjustesJson).HasColumnType("jsonb");
        });
        b.Entity<RegistroAuditoria>(r =>
        {
            r.HasIndex(x => x.FechaHora);
            r.Property(x => x.DetalleJson).HasColumnType("text");
        });
        b.Entity<Articulo>(a =>
        {
            // Sin talle ni color el detalle es null: también ahí el código tiene que ser único. «text»: Dux distingue mayúsculas.
            a.HasIndex(x => new { x.Codigo, x.IdDetalle }).IsUnique().AreNullsDistinct(false);
            a.Property(x => x.Codigo).HasColumnType("text");
            a.Property(x => x.Busqueda).HasColumnType("text");
            a.Property(x => x.CodigosBarra).HasColumnType("text[]");
            a.HasOne<Ubicacion>().WithMany().HasForeignKey(x => x.UbicacionFijaId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Movimiento>(m =>
        {
            m.HasIndex(x => x.FechaHora);
            m.HasIndex(x => x.ArticuloId);
            m.HasIndex(x => x.DesdeId);
            m.HasIndex(x => x.HaciaId);
            m.HasIndex(x => new { x.UsuarioId, x.FechaHora });
            // Cada movimiento se deshace una sola vez.
            m.HasIndex(x => x.DeshaceId).IsUnique();
            // Una lectura, un movimiento: un reintento por un corte de red no lo duplica.
            m.HasIndex(x => x.IdLectura).IsUnique();
            m.Property(x => x.Cantidad).HasPrecision(14, 3);
            m.Property(x => x.Usuario).HasColumnType("text");
            m.Property(x => x.Nota).HasColumnType("text").HasMaxLength(200);
            m.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<Ubicacion>().WithMany().HasForeignKey(x => x.DesdeId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<Ubicacion>().WithMany().HasForeignKey(x => x.HaciaId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<Usuario>().WithMany().HasForeignKey(x => x.UsuarioId).OnDelete(DeleteBehavior.Restrict);
            m.HasOne<Movimiento>().WithMany().HasForeignKey(x => x.DeshaceId).OnDelete(DeleteBehavior.Restrict);
            m.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Movimientos_CantidadPositiva", "\"Cantidad\" > 0");
                t.HasCheckConstraint("CK_Movimientos_DesdeOHacia", "\"DesdeId\" IS NOT NULL OR \"HaciaId\" IS NOT NULL");
                t.HasCheckConstraint("CK_Movimientos_DistintoLugar", "\"DesdeId\" IS DISTINCT FROM \"HaciaId\"");
            });
        });
        b.Entity<ConexionDux>().Property(x => x.TokenCifrado).HasColumnType("text");
        b.Entity<ConexionDux>().Property(x => x.TokenUltimos4).HasColumnType("text");
        b.Entity<SincronizacionDux>().HasIndex(x => x.Inicio);
        b.Entity<Plano>(p =>
        {
            p.Property(x => x.CroquisTipo).HasColumnType("text");
            p.Property(x => x.CroquisHuella).HasColumnType("text");
            p.Property(x => x.Contorno).HasColumnType("text");
        });
        b.Entity<CroquisImagen>(i =>
        {
            i.ToTable("CroquisImagenes");
            i.Property(x => x.Tipo).HasColumnType("text");
            i.Property(x => x.Datos).HasColumnType("bytea");
        });
        b.Entity<Sector>(s => s.Property(x => x.Color).HasColumnType("text"));
        // Los códigos repetidos los frena la validación del guardado; la base lo asegura en las ubicaciones.
        b.Entity<Estanteria>(e => e.HasOne<Sector>().WithMany().HasForeignKey(x => x.SectorId).OnDelete(DeleteBehavior.SetNull));
        b.Entity<Ubicacion>(u =>
        {
            u.ToTable("Ubicaciones");
            u.HasIndex(x => x.Codigo).IsUnique().HasFilter("\"Activa\"");
            u.HasIndex(x => new { x.EstanteriaId, x.Nivel, x.Posicion }).IsUnique();
            u.HasIndex(x => x.ZonaId).IsUnique();
            u.HasOne<Estanteria>().WithMany().HasForeignKey(x => x.EstanteriaId).OnDelete(DeleteBehavior.Restrict);
            u.HasOne<Zona>().WithMany().HasForeignKey(x => x.ZonaId).OnDelete(DeleteBehavior.Restrict);
            u.ToTable(t => t.HasCheckConstraint("CK_Ubicaciones_EstanteriaOZona", "(\"EstanteriaId\" IS NULL) <> (\"ZonaId\" IS NULL)"));
        });
        b.Entity<DataProtectionKey>().Property(x => x.FriendlyName).HasColumnType("text");
        b.Entity<DataProtectionKey>().Property(x => x.Xml).HasColumnType("text");
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        foreach (var e in ChangeTracker.Entries<Entidad>())
        {
            if (e.State == EntityState.Added) e.Entity.CreadoEn = DateTimeOffset.UtcNow;
            if (e.State == EntityState.Modified) e.Entity.ModificadoEn = DateTimeOffset.UtcNow;
        }
        Auditar();
        return await base.SaveChangesAsync(ct);
    }

    private void Auditar()
    {
        var persona = contexto?.HttpContext?.User;
        if (persona?.Identity?.IsAuthenticated != true) return;
        var entradas = ChangeTracker.Entries<Entidad>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        foreach (var entrada in entradas)
        {
            var cambios = new Dictionary<string, object?>();
            foreach (var p in entrada.Properties.Where(p => !SinDetalle.Contains(p.Metadata.Name)))
            {
                var antes = entrada.State == EntityState.Added ? null : p.OriginalValue;
                var ahora = entrada.State == EntityState.Deleted ? null : p.CurrentValue;
                if (!Equals(antes, ahora)) cambios[p.Metadata.Name] = new { antes, ahora };
            }
            // De la contraseña se registra que cambió, nunca su valor.
            if (entrada is { State: EntityState.Modified, Entity: Usuario u } &&
                !Equals(entrada.OriginalValues[nameof(Usuario.PasswordHash)], u.PasswordHash))
                cambios["Contraseña"] = new { antes = (string?)null, ahora = "cambiada" };
            if (cambios.Count == 0) continue;
            RegistrosAuditoria.Add(new RegistroAuditoria
            {
                FechaHora = DateTimeOffset.UtcNow, UsuarioId = persona.IdUsuario(), Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = entrada.State switch { EntityState.Added => "Alta", EntityState.Modified => "Cambio", _ => "Baja" },
                Entidad = entrada.Metadata.ClrType.Name, EntidadId = entrada.Entity.Id.ToString(),
                Descripcion = entrada.Entity.Etiqueta, DetalleJson = JsonSerializer.Serialize(cambios, Json),
            });
        }
    }
}
