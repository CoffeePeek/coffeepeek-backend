using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeePeek.Shared.Web.Extensions;

public static class ServiceDataProtection
{
    public static void AddServiceDataProtection(this WebApplicationBuilder builder, string serviceName)
    {
        var directory = builder.Configuration["DataProtection:KeyDirectory"];
        if (string.IsNullOrEmpty(directory))
            return;

        if (!Path.IsPathFullyQualified(directory))
            throw new InvalidOperationException("DataProtection:KeyDirectory must be an absolute path.");

        var encodedCertificate = builder.Configuration["DataProtection:Certificate"];
        if (string.IsNullOrWhiteSpace(encodedCertificate))
            throw new InvalidOperationException("DataProtection:Certificate is required with a persistent key directory.");

        var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(encodedCertificate),
            password: null, X509KeyStorageFlags.EphemeralKeySet);
        using var key = certificate.GetRSAPrivateKey();
        if (key is null)
        {
            certificate.Dispose();
            throw new InvalidOperationException("DataProtection:Certificate must have an RSA private key.");
        }

        builder.Services.AddDataProtection()
            .SetApplicationName($"CoffeePeek.{serviceName}")
            .PersistKeysToFileSystem(new DirectoryInfo(directory))
            .ProtectKeysWithCertificate(certificate);
    }
}
