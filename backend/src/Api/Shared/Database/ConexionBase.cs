using Npgsql;

namespace Api.Shared.Database;

public static class ConexionBase
{
    /// <summary>
    /// Connection string de PostgreSQL. Usa <c>ConnectionStrings:Default</c> si está definida; si no,
    /// <c>DATABASE_URL</c> (formato <c>postgresql://usuario:clave@host:puerto/base</c>, el que inyecta Railway).
    /// </summary>
    public static string Resolver(IConfiguration configuracion)
    {
        var conexion = configuracion.GetConnectionString("Default");
        if (!string.IsNullOrWhiteSpace(conexion)) return conexion;
        var url = configuracion["DATABASE_URL"];
        if (!string.IsNullOrWhiteSpace(url)) return DesdeUrl(url);
        throw new InvalidOperationException(
            "Falta la conexión a la base: definí ConnectionStrings__Default o DATABASE_URL.");
    }

    internal static string DesdeUrl(string url)
    {
        var uri = new Uri(url);
        if (uri.Scheme is not ("postgres" or "postgresql"))
            throw new InvalidOperationException("DATABASE_URL debe empezar con postgres:// o postgresql://.");
        var credenciales = uri.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credenciales[0]),
            Password = credenciales.Length > 1 ? Uri.UnescapeDataString(credenciales[1]) : null,
            SslMode = ModoSsl(Parametros(uri).GetValueOrDefault("sslmode"))
        }.ConnectionString;
    }

    /// <summary>Parámetros de la query string (?sslmode=require&amp;…), con nombres sin distinguir mayúsculas.</summary>
    private static Dictionary<string, string> Parametros(Uri uri)
    {
        var parametros = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var par in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var partes = par.Split('=', 2);
            parametros[Uri.UnescapeDataString(partes[0])] = partes.Length > 1 ? Uri.UnescapeDataString(partes[1]) : "";
        }
        return parametros;
    }

    /// <summary>Valores de sslmode de libpq; sin parámetro se usa Prefer.</summary>
    private static SslMode ModoSsl(string? valor) => valor?.Trim().ToLowerInvariant() switch
    {
        null => SslMode.Prefer,
        "disable" => SslMode.Disable,
        "allow" => SslMode.Allow,
        "prefer" => SslMode.Prefer,
        "require" => SslMode.Require,
        "verify-ca" => SslMode.VerifyCA,
        "verify-full" => SslMode.VerifyFull,
        _ => throw new InvalidOperationException(
            $"DATABASE_URL tiene un sslmode inválido («{valor}»). Valores admitidos: disable, allow, prefer, require, verify-ca o verify-full.")
    };
}
