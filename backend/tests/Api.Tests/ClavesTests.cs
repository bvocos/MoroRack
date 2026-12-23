using System.Net;
using System.Net.Http.Json;
using Api.Features.Productos.Dux;
using Api.Shared;
using Api.Shared.Database;
using Api.Tests.Dux;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

/// <summary>Las claves de Data Protection cifradas con el certificado, y que la sesión y el token sobrevivan a un reinicio.</summary>
public sealed class ClavesTests : IAsyncLifetime
{
    private readonly BasePrueba datos = new();
    private readonly ServidorDuxFalso dux = new();

    public Task InitializeAsync() => datos.InitializeAsync();
    public Task DisposeAsync() => datos.DisposeAsync();

    /// <param name="sinCifrar">Como la versión anterior: guarda las claves nuevas sin cifrar.</param>
    private ApiPrueba Api(string? certificado = null, bool sinCifrar = false) => new(datos.Conexion, certificado: certificado, servicios: s =>
    {
        s.AddHttpClient<DuxCliente>().ConfigurePrimaryHttpMessageHandler(() => dux);
        s.AddSingleton<EsperaDux>(new EsperaRegistrada());
        if (sinCifrar) s.PostConfigure<KeyManagementOptions>(o => o.XmlEncryptor = null);
    });

    private static HttpClient Cliente(ApiPrueba api, CookieContainer galletas) => api.CreateDefaultClient(new CookieContainerHandler(galletas));

    /// <summary>Entra como admin, cambia la contraseña provisoria y carga el token de Dux.</summary>
    private static async Task EntrarYCargarToken(ApiPrueba api, CookieContainer galletas)
    {
        var c = Cliente(api, galletas);
        (await ApiPrueba.Entrar(c, "admin", ApiPrueba.PasswordInicial)).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync("/api/sesion/password",
            new { passwordActual = ApiPrueba.PasswordInicial, passwordNueva = ApiPrueba.PasswordPropia })).EnsureSuccessStatusCode();
        (await c.PutAsJsonAsync("/api/dux/token", new { token = ServidorDuxFalso.TokenDePrueba })).EnsureSuccessStatusCode();
    }

    private static string? TokenGuardado(ApiPrueba api)
    {
        using var alcance = api.Services.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<AppDbContext>();
        return alcance.ServiceProvider.GetRequiredService<TokenDux>().Obtener(db.ConexionesDux.Single());
    }

    private static List<string> Claves(ApiPrueba api)
    {
        using var alcance = api.Services.CreateScope();
        return alcance.ServiceProvider.GetRequiredService<AppDbContext>().DataProtectionKeys.Select(k => k.Xml!).ToList();
    }

    [Fact]
    public async Task Fuera_de_Development_sin_certificado_no_arranca_y_dice_que_variable_falta()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion, conCertificado: false);
        var error = Assert.ThrowsAny<Exception>(() => api.CreateClient());
        Assert.Contains(ClavesProteccion.VariableCertificado, error.ToString());
    }

    [Fact]
    public async Task Un_certificado_que_no_se_puede_abrir_frena_el_arranque_sin_mostrarlo()
    {
        if (!datos.Disponible) return;
        await using var api = new ApiPrueba(datos.Conexion, certificado: "esto-no-es-un-pfx");
        var error = Assert.ThrowsAny<Exception>(() => api.CreateClient());
        Assert.Contains(ClavesProteccion.VariableCertificado, error.ToString());
        Assert.DoesNotContain("esto-no-es-un-pfx", error.ToString());
    }

    [Fact]
    public async Task La_clave_queda_cifrada_en_la_base_y_la_sesion_y_el_token_siguen_tras_reiniciar()
    {
        if (!datos.Disponible) return;
        var galletas = new CookieContainer();
        await using (var api = Api())
        {
            await EntrarYCargarToken(api, galletas);
            var claves = Claves(api);
            Assert.NotEmpty(claves);
            Assert.All(claves, xml =>
            {
                Assert.Contains("<encryptedSecret", xml);
                Assert.DoesNotContain("<masterKey", xml);
            });
        }
        await using var reiniciada = Api();
        Assert.Equal(HttpStatusCode.OK, (await Cliente(reiniciada, galletas).GetAsync("/api/sesion")).StatusCode);
        Assert.Equal(ServidorDuxFalso.TokenDePrueba, TokenGuardado(reiniciada));
    }

    [Fact]
    public async Task Las_claves_viejas_sin_cifrar_se_siguen_leyendo_con_el_certificado()
    {
        if (!datos.Disponible) return;
        var galletas = new CookieContainer();
        await using (var vieja = Api(sinCifrar: true))
        {
            await EntrarYCargarToken(vieja, galletas);
            Assert.All(Claves(vieja), xml => Assert.Contains("<masterKey", xml));
        }
        await using var nueva = Api();
        Assert.Equal(HttpStatusCode.OK, (await Cliente(nueva, galletas).GetAsync("/api/sesion")).StatusCode);
        Assert.Equal(ServidorDuxFalso.TokenDePrueba, TokenGuardado(nueva));
    }

    [Fact]
    public async Task Un_certificado_vencido_sigue_cifrando_y_descifrando()
    {
        if (!datos.Disponible) return;
        var vencido = ApiPrueba.NuevoCertificado(vencido: true);
        var galletas = new CookieContainer();
        await using (var api = Api(vencido))
        {
            await EntrarYCargarToken(api, galletas);
            Assert.All(Claves(api), xml => Assert.Contains("<encryptedSecret", xml));
        }
        await using var reiniciada = Api(vencido);
        Assert.Equal(HttpStatusCode.OK, (await Cliente(reiniciada, galletas).GetAsync("/api/sesion")).StatusCode);
        Assert.Equal(ServidorDuxFalso.TokenDePrueba, TokenGuardado(reiniciada));
    }

    [Fact]
    public async Task Con_otro_certificado_hay_que_volver_a_entrar_y_a_cargar_el_token()
    {
        if (!datos.Disponible) return;
        var galletas = new CookieContainer();
        await using (var api = Api()) await EntrarYCargarToken(api, galletas);
        await using var otra = Api(ApiPrueba.NuevoCertificado());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Cliente(otra, galletas).GetAsync("/api/sesion")).StatusCode);
        Assert.Null(TokenGuardado(otra));
    }
}
