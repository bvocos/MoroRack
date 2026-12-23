using System.Security.Cryptography;
using Api.Shared.Database;
using Microsoft.AspNetCore.DataProtection;

namespace Api.Features.Pedidos.TiendaNube;

/// <summary>
/// El «Client Secret» de la aplicación y el token de la tienda, cifrados con Data Protection como el token de Dux. Nunca
/// vuelven por la API (sólo los últimos 4 caracteres) ni van a la auditoría.
/// </summary>
public sealed class SecretosTiendaNube(IDataProtectionProvider proveedor, ILogger<SecretosTiendaNube> log)
{
    public const int LargoMinimo = 16;
    public const int LargoMaximo = 500;
    private readonly IDataProtector secretos = proveedor.CreateProtector("TiendaNube.Secreto");
    private readonly IDataProtector tokens = proveedor.CreateProtector("TiendaNube.Token");

    public void GuardarSecreto(ConexionTiendaNube c, string secreto) => (c.SecretoCifrado, c.SecretoUltimos4) = (secretos.Protect(secreto), secreto[^4..]);
    public void GuardarToken(ConexionTiendaNube c, string token) => (c.TokenCifrado, c.TokenUltimos4) = (tokens.Protect(token), token[^4..]);

    public string? Secreto(ConexionTiendaNube? c) => Descifrar(secretos, c?.SecretoCifrado, "el Client Secret");
    public string? Token(ConexionTiendaNube? c) => Descifrar(tokens, c?.TokenCifrado, "el token");

    private string? Descifrar(IDataProtector protector, string? cifrado, string que)
    {
        if (cifrado is null) return null;
        try { return protector.Unprotect(cifrado); }
        catch (CryptographicException)
        {
            log.LogError("No se pudo descifrar {Que} de Tienda Nube: hay que volver a cargarlo.", que);
            return null;
        }
    }
}
