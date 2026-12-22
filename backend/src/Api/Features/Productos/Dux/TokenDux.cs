using System.Security.Cryptography;
using Api.Shared.Database;
using Microsoft.AspNetCore.DataProtection;

namespace Api.Features.Productos.Dux;

/// <summary>
/// Token de Dux cifrado con Data Protection. Lo carga un administrador en el panel; nunca vuelve completo por la API ni se
/// lee de appsettings o de variables de entorno.
/// </summary>
public sealed class TokenDux(IDataProtectionProvider proveedor, ILogger<TokenDux> log)
{
    public const int LargoMinimo = 20;
    public const int LargoMaximo = 2000;
    private readonly IDataProtector protector = proveedor.CreateProtector("Dux.Token");

    public void Guardar(ConexionDux conexion, string token)
    {
        conexion.TokenCifrado = protector.Protect(token);
        conexion.TokenUltimos4 = token[^4..];
    }

    /// <summary>El token para llamar a Dux, o null si no hay o si se perdieron las claves que lo descifran.</summary>
    public string? Obtener(ConexionDux? conexion)
    {
        if (conexion?.TokenCifrado is not { } cifrado) return null;
        try { return protector.Unprotect(cifrado); }
        catch (CryptographicException)
        {
            log.LogError("No se pudo descifrar el token de Dux guardado: hay que volver a cargarlo.");
            return null;
        }
    }
}
