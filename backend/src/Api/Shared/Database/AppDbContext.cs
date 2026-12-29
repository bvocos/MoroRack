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
    public DbSet<Planta> Plantas => Set<Planta>();
    public DbSet<Plano> Planos => Set<Plano>();
    public DbSet<CroquisImagen> CroquisImagenes => Set<CroquisImagen>();
    public DbSet<Sector> Sectores => Set<Sector>();
    public DbSet<Estanteria> Estanterias => Set<Estanteria>();
    public DbSet<Zona> Zonas => Set<Zona>();
    public DbSet<MedidaArticulo> MedidasArticulos => Set<MedidaArticulo>();
    public DbSet<Contenedor> Contenedores => Set<Contenedor>();
    public DbSet<Ubicacion> Ubicaciones => Set<Ubicacion>();
    public DbSet<Recepcion> Recepciones => Set<Recepcion>();
    public DbSet<LineaRecepcion> LineasRecepcion => Set<LineaRecepcion>();
    public DbSet<PlanAbc> PlanesAbc => Set<PlanAbc>();
    public DbSet<ResultadoAbc> ResultadosAbc => Set<ResultadoAbc>();
    public DbSet<JornadaCiclica> JornadasCiclicas => Set<JornadaCiclica>();
    public DbSet<Movimiento> Movimientos => Set<Movimiento>();
    public DbSet<ConexionTiendaNube> ConexionesTiendaNube => Set<ConexionTiendaNube>();
    public DbSet<RevisionTiendaNube> RevisionesTiendaNube => Set<RevisionTiendaNube>();
    public DbSet<EstadoAutorizacion> EstadosAutorizacion => Set<EstadoAutorizacion>();
    public DbSet<DiagnosticoTiendaNube> DiagnosticosTiendaNube => Set<DiagnosticoTiendaNube>();
    public DbSet<AvisoTiendaNube> AvisosTiendaNube => Set<AvisoTiendaNube>();
    public DbSet<Pedido> Pedidos => Set<Pedido>();
    public DbSet<LineaPedido> LineasPedido => Set<LineaPedido>();
    public DbSet<EleccionVariante> EleccionesVariante => Set<EleccionVariante>();
    public DbSet<ConfiguracionAjustesDux> ConfiguracionesAjustesDux => Set<ConfiguracionAjustesDux>();
    public DbSet<ConteoTotal> ConteosTotales => Set<ConteoTotal>();
    public DbSet<AjusteDux> AjustesDux => Set<AjusteDux>();
    public DbSet<FotoTiendaNube> FotosTiendaNube => Set<FotoTiendaNube>();
    /// <summary>Claves que firman la cookie de sesión: en la base, un despliegue no cierra las sesiones.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    // Sin escapar acentos: así se puede buscar «Recepción» en el detalle.
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly HashSet<string> SinDetalle =
        [nameof(Usuario.PasswordHash), nameof(Usuario.SelloSeguridad), nameof(ConexionDux.TokenCifrado), nameof(ConexionTiendaNube.SecretoCifrado), nameof(Entidad.CreadoEn), nameof(Entidad.ModificadoEn), nameof(Entidad.Id)];

    protected override void ConfigureConventions(ModelConfigurationBuilder c)
    {
        // citext: comparaciones, búsquedas e índices únicos sin distinguir mayúsculas («Fabio» = «fabio»).
        c.Properties<string>().HaveColumnType("citext");
        c.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PlanAbc>().Property(p=>p.Id).ValueGeneratedNever();
        b.Entity<ResultadoAbc>().HasIndex(r=>r.ArticuloId);
        b.Entity<JornadaCiclica>(j =>
        {
            j.HasIndex(x => new { x.OperarioId, x.Fecha });
            j.HasMany(x => x.Lineas).WithOne().HasForeignKey(x => x.JornadaId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ConteoCiclico>().HasIndex(x => new { x.JornadaId, x.UbicacionId, x.ArticuloId }).IsUnique();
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
        b.Entity<Recepcion>(r =>
        {
            r.HasIndex(x => new { x.Origen, x.Referencia }).IsUnique();
            r.HasOne<Ubicacion>().WithMany().HasForeignKey(x => x.UbicacionId).OnDelete(DeleteBehavior.Restrict);
            r.HasMany(x => x.Lineas).WithOne().HasForeignKey(x => x.RecepcionId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LineaRecepcion>(l =>
        {
            l.HasKey(x => new { x.RecepcionId, x.ArticuloId });
            l.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Movimiento>(m =>
        {
            m.HasOne<Recepcion>().WithMany().HasForeignKey(x => x.RecepcionId).OnDelete(DeleteBehavior.Restrict);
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
            m.HasIndex(x => x.LineaPedidoId);
            m.HasOne<LineaPedido>().WithMany().HasForeignKey(x => x.LineaPedidoId).OnDelete(DeleteBehavior.Restrict);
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
        b.Entity<ConexionTiendaNube>(c =>
        {
            c.ToTable("ConexionesTiendaNube");
            foreach (var p in new[] { nameof(ConexionTiendaNube.IdAplicacion), nameof(ConexionTiendaNube.SecretoCifrado), nameof(ConexionTiendaNube.SecretoUltimos4),
                nameof(ConexionTiendaNube.TokenCifrado), nameof(ConexionTiendaNube.TokenUltimos4), nameof(ConexionTiendaNube.Alcances), nameof(ConexionTiendaNube.NombreTienda) })
                c.Property(p).HasColumnType("text");
        });
        b.Entity<RevisionTiendaNube>(r => { r.ToTable("RevisionesTiendaNube"); r.Property(x => x.UltimoError).HasColumnType("text"); });
        b.Entity<EstadoAutorizacion>(e =>
        {
            e.ToTable("EstadosAutorizacion");
            e.HasIndex(x => x.Huella).IsUnique();
            e.Property(x => x.Huella).HasColumnType("text");
            e.Property(x => x.Sello).HasColumnType("text");
            e.Property(x => x.HuellaNavegador).HasColumnType("text");
        });
        b.Entity<DiagnosticoTiendaNube>(d => { d.ToTable("DiagnosticosTiendaNube"); d.Property(x => x.ResultadoJson).HasColumnType("jsonb"); });
        b.Entity<AvisoTiendaNube>(a =>
        {
            a.ToTable("AvisosTiendaNube");
            a.HasIndex(x => x.ProcesadoEn);
            a.Property(x => x.Evento).HasColumnType("text").HasMaxLength(100);
            a.Property(x => x.Error).HasColumnType("text");
            a.Property(x => x.PedidosJson).HasColumnType("text");
        });
        b.Entity<Pedido>(p =>
        {
            p.HasIndex(x => x.IdTiendaNube).IsUnique();
            p.HasIndex(x => x.Estado);
            p.Property(x => x.Version).IsRowVersion();
            p.Property(x => x.Comprador).HasColumnType("text").HasMaxLength(200);
            p.Property(x => x.FormaEntrega).HasMaxLength(200);
            p.Property(x => x.TraidoPor).HasMaxLength(200);
            foreach (var t in new[] { nameof(Pedido.EstadoTienda), nameof(Pedido.PagoTienda), nameof(Pedido.EnvioTienda), nameof(Pedido.ArmandoPor),
                nameof(Pedido.ArmadoPor), nameof(Pedido.ControladoPor), nameof(Pedido.DespachadoPor) })
                p.Property(t).HasColumnType("text");
            p.HasMany(x => x.Lineas).WithOne().HasForeignKey(x => x.PedidoId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LineaPedido>(l =>
        {
            l.ToTable("LineasPedido");
            l.HasIndex(x => new { x.PedidoId, x.IdTiendaNube }).IsUnique();
            l.Property(x => x.Cantidad).HasPrecision(14, 3);
            l.Property(x => x.Controlado).HasPrecision(14, 3);
            l.Property(x => x.DelLocal).HasPrecision(14, 3);
            // «text»: el SKU se compara con el código de Dux, que distingue mayúsculas.
            l.Property(x => x.Sku).HasColumnType("text");
            l.Property(x => x.Nombre).HasColumnType("text");
            l.Property(x => x.Variante).HasColumnType("text");
            l.Property(x => x.Motivo).HasColumnType("text");
            l.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<EleccionVariante>(e =>
        {
            e.ToTable("EleccionesVariante");
            e.HasKey(x => x.IdVariante);
            e.Property(x => x.IdVariante).ValueGeneratedNever();
            e.Property(x => x.Usuario).HasColumnType("text");
            e.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Planta>().HasData(new Planta { Id = Plano.IdUnico });
        b.Entity<Plano>().HasOne<Planta>().WithOne().HasForeignKey<Plano>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Sector>().HasOne<Planta>().WithMany().HasForeignKey(x => x.PlantaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Zona>().HasOne<Planta>().WithMany().HasForeignKey(x => x.PlantaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Estanteria>().HasOne<Planta>().WithMany().HasForeignKey(x => x.PlantaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ubicacion>().HasOne<Planta>().WithMany().HasForeignKey(x => x.PlantaId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ConfiguracionAjustesDux>(c =>
        {
            c.ToTable("ConfiguracionesAjustesDux");
            c.Property(x => x.Modo).HasConversion<string>().HasColumnType("text");
            c.Property(x => x.Sucursal).HasColumnType("text");
            c.Property(x => x.Personal).HasColumnType("text");
            c.Property(x => x.ModificadoPor).HasColumnType("text");
            c.Property(x => x.Version).IsRowVersion();
        });
        b.Entity<ConteoTotal>(c =>
        {
            c.ToTable("ConteosTotales");
            c.HasIndex(x => x.IdLectura).IsUnique();
            c.HasIndex(x => new { x.ArticuloId, x.FechaHora });
            c.Property(x => x.Usuario).HasColumnType("text");
            c.Property(x => x.DetalleJson).HasColumnType("jsonb");
            foreach (var p in new[] { "ContadoDeposito", "ContadoLocal", "StockDux", "Pendiente", "VendidasSinSalir", "Diferencia" }) c.Property(p).HasPrecision(14, 3);
            c.Property(x => x.MovimientosDux).HasColumnType("jsonb");
            c.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<AjusteDux>(a =>
        {
            a.ToTable("AjustesDux");
            a.HasIndex(x => x.CodExterno).IsUnique();
            a.HasIndex(x => x.Estado);
            a.HasIndex(x => x.ArticuloId);
            a.Property(x => x.Estado).HasConversion<string>().HasColumnType("text");
            a.Property(x => x.Modo).HasConversion<string>().HasColumnType("text");
            foreach (var p in new[] { "CodItem", "CodExterno", "CreadoPor", "AprobadoPor", "Motivo" }) a.Property(p).HasColumnType("text");
            foreach (var p in new[] { "Diferencia", "StockEsperado", "StockVerificado" }) a.Property(p).HasPrecision(14, 3);
            a.Property(x => x.Version).IsRowVersion();
            a.HasOne<ConteoTotal>().WithMany().HasForeignKey(x => x.ConteoId).OnDelete(DeleteBehavior.Restrict);
            a.HasOne<Articulo>().WithMany().HasForeignKey(x => x.ArticuloId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FotoTiendaNube>(f =>
        {
            f.ToTable("FotosTiendaNube");
            f.HasKey(x => new { x.IdProducto, x.IdVariante });
            f.Property(x => x.Url).HasColumnType("text");
            f.HasIndex(x => x.ActualizadaEn);
        });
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
        // La ubicación de un sector: una por sector. Si el sector se quita, la zona queda inactiva y sin él (su historial sigue).
        b.Entity<Zona>(z =>
        {
            z.HasIndex(x => x.SectorId).IsUnique().HasFilter("\"SectorId\" IS NOT NULL");
            z.HasOne<Sector>().WithMany().HasForeignKey(x => x.SectorId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<MedidaArticulo>().HasOne<Articulo>().WithOne()
            .HasForeignKey<MedidaArticulo>(m => m.Id).OnDelete(DeleteBehavior.Restrict);

        b.Entity<Contenedor>(c =>
        {
            c.HasOne<Ubicacion>().WithOne().HasForeignKey<Contenedor>(x => x.Id).OnDelete(DeleteBehavior.Restrict);
            c.HasOne<Ubicacion>().WithMany().HasForeignKey(x => x.NichoId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Ubicacion>(u =>
        {
            u.ToTable("Ubicaciones");
            u.HasIndex(x => x.Codigo).IsUnique().HasFilter("\"Activa\"");
            u.HasIndex(x => new { x.EstanteriaId, x.Nivel, x.Posicion, x.CaraB }).IsUnique();
            u.HasIndex(x => x.ZonaId).IsUnique();
            u.HasOne<Estanteria>().WithMany().HasForeignKey(x => x.EstanteriaId).OnDelete(DeleteBehavior.Restrict);
            u.HasOne<Zona>().WithMany().HasForeignKey(x => x.ZonaId).OnDelete(DeleteBehavior.Restrict);
            u.ToTable(t => t.HasCheckConstraint("CK_Ubicaciones_EstanteriaOZona", "num_nonnulls(\"EstanteriaId\", \"ZonaId\") + \"EsContenedor\"::int = 1"));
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
        // Cuándo cambió el estado de cada pedido, sin importar quién lo cambió.
        foreach (var e in ChangeTracker.Entries<Pedido>())
            if (e.State == EntityState.Added || e.State == EntityState.Modified && e.Property(p => p.Estado).IsModified
                && !Equals(e.Property(p => p.Estado).OriginalValue, e.Entity.Estado))
                e.Entity.EstadoDesde = DateTimeOffset.UtcNow;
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
                FechaHora = DateTimeOffset.UtcNow,
                UsuarioId = persona.IdUsuario(),
                Usuario = persona.FindFirstValue("usuario") ?? "",
                Accion = entrada.State switch { EntityState.Added => "Alta", EntityState.Modified => "Cambio", _ => "Baja" },
                Entidad = entrada.Metadata.ClrType.Name,
                EntidadId = entrada.Entity.Id.ToString(),
                Descripcion = entrada.Entity.Etiqueta,
                DetalleJson = JsonSerializer.Serialize(cambios, Json),
            });
        }
    }
}
