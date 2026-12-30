using System.Text.Json.Serialization;
using Api.Features.Usuarios;
using Api.Shared;
using Api.Shared.Database;
using Api.Shared.Modulos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseNpgsql(ConexionBase.Resolver(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHttpContextAccessor();
// Todo pide sesión, salvo lo marcado con AllowAnonymous.
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
// Railway termina TLS antes del contenedor: confiar en X-Forwarded-Proto para ver el esquema real. La IP del cliente la
// escribe su borde en X-Real-IP; X-Forwarded-For termina con la de un proxy interno que comparten muchos clientes, y el
// límite de intentos de entrada es por IP.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardedForHeaderName = "X-Real-IP";
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
ClavesProteccion.Configurar(builder.Services, builder.Configuration, builder.Environment);
foreach (var modulo in CatalogoModulos.Instalados) modulo.Registrar(builder.Services, builder.Configuration);

var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseDefaultFiles();
app.UseStaticFiles(ArchivosWeb.Opciones);
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.Use(Sesion.ExigirPasswordPropia);
app.UseAuthorization();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
foreach (var modulo in CatalogoModulos.Instalados) modulo.Mapear(app);
// Una ruta de API inexistente es un 404, no la página del panel.
app.Map("/api/{**resto}", () => Results.NotFound());
// Un archivo de una versión anterior que ya no existe es un 404, no la página del panel: así el navegador sabe que falló.
app.Map("/assets/{**resto}", () => Results.NotFound()).AllowAnonymous();
app.MapFallbackToFile("index.html", ArchivosWeb.Opciones).AllowAnonymous();
await Arranque.PrepararBase(app);
app.Run();

public partial class Program { }
