using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Api.Tests;

/// <summary>La API completa contra la base indicada.</summary>
internal sealed class ApiPrueba(string conexion, bool migrar = true, string? passwordInicial = ApiPrueba.PasswordInicial,
    Action<IServiceCollection>? servicios = null, bool conCertificado = true, string? certificado = null, string? raizWeb = null) : WebApplicationFactory<Program>
{
    public const string PasswordInicial = "Inicial-de-prueba-1";
    public const string PasswordPropia = "Propia-de-prueba-2";

    /// <summary>Uno por corrida: «Testing» no es Development, así que la API exige el certificado igual que en producción.</summary>
    public static readonly string Certificado = NuevoCertificado();

    /// <summary>Un PFX autofirmado, sin contraseña, en base64: lo que va en <c>DataProtection__Certificado</c>.</summary>
    public static string NuevoCertificado(bool vencido = false)
    {
        using var rsa = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=MoroRack pruebas", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var hasta = vencido ? DateTimeOffset.UtcNow.AddDays(-1) : DateTimeOffset.UtcNow.AddYears(1);
        using var cert = pedido.CreateSelfSigned(hasta.AddYears(-2), hasta);
        return Convert.ToBase64String(cert.Export(X509ContentType.Pkcs12));
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("DataProtection:Certificado", conCertificado ? certificado ?? Certificado : "");
        builder.UseSetting("ConnectionStrings:Default", conexion);
        builder.UseSetting("Base:MigrarAlIniciar", migrar ? "true" : "false");
        // Las pruebas llaman a la sincronización directamente.
        builder.UseSetting("Dux:RevisarCadaSegundos", "0");
        builder.UseSetting("TiendaNube:RevisarCadaSegundos", "0");
        if (servicios is not null) builder.ConfigureTestServices(servicios);
        // La web compilada (wwwroot) no está en las pruebas: la que se pida, armada a mano.
        if (raizWeb is not null) builder.UseWebRoot(raizWeb);
        builder.UseSetting("Admin:PasswordInicial", passwordInicial ?? "");
    }

    public static Task<HttpResponseMessage> Entrar(HttpClient c, string usuario, string password) =>
        c.PostAsJsonAsync("/api/sesion/entrar", new { usuario, password });

    /// <summary>Una sesión abierta, con la contraseña provisoria ya reemplazada.</summary>
    public async Task<HttpClient> Sesion(string usuario, string provisoria = PasswordInicial)
    {
        var c = CreateClient();
        if ((await Entrar(c, usuario, PasswordPropia)).IsSuccessStatusCode) return c;
        (await Entrar(c, usuario, provisoria)).EnsureSuccessStatusCode();
        (await c.PostAsJsonAsync("/api/sesion/password", new { passwordActual = provisoria, passwordNueva = PasswordPropia })).EnsureSuccessStatusCode();
        return c;
    }
}

/// <summary>Una base temporal por clase de prueba. Sin <c>TEST_SQL_CONNECTION</c> se omiten localmente; en CI es obligatoria.</summary>
public sealed class BasePrueba : IAsyncLifetime
{
    private readonly string? maestra = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION");
    private readonly string nombre = $"mororack_test_{Guid.NewGuid():N}";

    public bool Disponible => !string.IsNullOrWhiteSpace(maestra);
    public string Conexion => new NpgsqlConnectionStringBuilder(maestra) { Database = nombre }.ConnectionString;

    public async Task InitializeAsync()
    {
        if (Disponible) await Ejecutar($"CREATE DATABASE \"{nombre}\"");
        else Assert.True(Environment.GetEnvironmentVariable("CI") is null, "En CI falta TEST_SQL_CONNECTION.");
    }

    public async Task DisposeAsync()
    {
        if (Disponible) await Ejecutar($"DROP DATABASE IF EXISTS \"{nombre}\" WITH (FORCE)");
    }

    private async Task Ejecutar(string sql)
    {
        await using var conexion = new NpgsqlConnection(maestra);
        await conexion.OpenAsync();
        await using var comando = new NpgsqlCommand(sql, conexion);
        await comando.ExecuteNonQueryAsync();
    }
}
