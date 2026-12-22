using System.Text.Json.Serialization;
using Api.Shared.Database;
using Api.Shared.Modulos;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseNpgsql(ConexionBase.Resolver(sp.GetRequiredService<IConfiguration>())));
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddSingleton(TimeProvider.System);
// Railway termina TLS antes del contenedor: confiar en X-Forwarded-* para ver el esquema real.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownNetworks.Clear();
    o.KnownProxies.Clear();
});
foreach (var modulo in CatalogoModulos.Instalados) modulo.Registrar(builder.Services, builder.Configuration);

var app = builder.Build();
app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
foreach (var modulo in CatalogoModulos.Instalados) modulo.Mapear(app);
// Una ruta de API inexistente es un 404, no la página del panel.
app.Map("/api/{**resto}", () => Results.NotFound());
app.MapFallbackToFile("index.html");
app.Run();

public partial class Program { }
