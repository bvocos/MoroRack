using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Api.Shared.Database;
using Microsoft.AspNetCore.DataProtection;

namespace Api.Shared;

/// <summary>
/// Las claves de Data Protection (cookie de sesión y token de Dux) se guardan en la base. Fuera de Development se cifran con
/// un certificado propio que llega por variable de entorno, así una copia de la base sola no alcanza para abrirlas.
/// Las claves viejas sin cifrar se siguen leyendo: el cifrado se aplica a las que se crean de acá en adelante.
/// </summary>
public static class ClavesProteccion
{
    public const string VariableCertificado = "DataProtection__Certificado";
    public const string VariablePassword = "DataProtection__CertificadoPassword";

    public static void Configurar(IServiceCollection servicios, IConfiguration configuracion, IHostEnvironment entorno)
    {
        var proteccion = servicios.AddDataProtection().SetApplicationName("MoroRack").PersistKeysToDbContext<AppDbContext>();
        var certificado = Cargar(configuracion);
        if (certificado is not null) proteccion.ProtectKeysWithCertificate(certificado);
        else if (!entorno.IsDevelopment())
            throw new InvalidOperationException(
                $"Falta la variable de entorno {VariableCertificado}: el certificado (PFX en base64) que cifra las claves de " +
                "la sesión y del token de Dux. Sin ella la API no arranca fuera de Development. Ver «Producción» en el README.");
    }

    /// <summary>El certificado de la configuración, o null si no hay. Si está pero no sirve, frena con un mensaje que no lo repite.</summary>
    private static X509Certificate2? Cargar(IConfiguration configuracion)
    {
        var texto = configuracion["DataProtection:Certificado"];
        if (string.IsNullOrWhiteSpace(texto)) return null;
        X509Certificate2 certificado;
        try
        {
            var bytes = Convert.FromBase64String(string.Concat(texto.Where(c => !char.IsWhiteSpace(c))));
            certificado = X509CertificateLoader.LoadPkcs12(bytes, configuracion["DataProtection:CertificadoPassword"],
                X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            throw new InvalidOperationException(
                $"{VariableCertificado} no es un PFX en base64 que se pueda abrir (¿falta o sobra {VariablePassword}?).");
        }
        if (certificado.GetRSAPrivateKey() is null)
            throw new InvalidOperationException($"El certificado de {VariableCertificado} tiene que traer su clave privada RSA.");
        return certificado;
    }
}
