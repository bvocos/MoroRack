using Microsoft.EntityFrameworkCore;

namespace Api.Shared.Database;

/// <summary>
/// Base de MoroRack. Todavía no tiene tablas: la primera migración llega con Usuarios (fase 1).
/// El esquema se administra sólo con migraciones de EF Core.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options);
