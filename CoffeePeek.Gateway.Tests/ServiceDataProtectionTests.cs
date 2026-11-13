using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml.Linq;
using CoffeePeek.Shared.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeePeek.Gateway.Tests;

public sealed class ServiceDataProtectionTests
{
    [Fact]
    public async Task ProtectsKeysAtRestAndDecryptsAfterRestart()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=CoffeePeek-Test", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(1));
        var encodedCertificate = Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
        var directory = Directory.CreateTempSubdirectory("CoffeePeek-keys-");
        try
        {
            string payload;
            await using (var app = Build(directory.FullName, encodedCertificate, "gateway"))
            {
                payload = app.Services.GetDataProtector("test").Protect("persistent data");
            }

            var key = XDocument.Load(Assert.Single(directory.EnumerateFiles("key-*.xml")).FullName);
            Assert.Contains(key.Descendants(), element => element.Name.LocalName == "encryptedSecret");
            Assert.DoesNotContain(key.Descendants(), element => element.Name.LocalName == "masterKey");

            await using var restarted = Build(directory.FullName, encodedCertificate, "gateway");
            Assert.Equal("persistent data", restarted.Services.GetDataProtector("test").Unprotect(payload));

            await using var otherService = Build(directory.FullName, encodedCertificate, "shops");
            Assert.Throws<CryptographicException>(() => otherService.Services.GetDataProtector("test").Unprotect(payload));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static WebApplication Build(string directory, string certificate, string service)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["DataProtection:KeyDirectory"] = directory;
        builder.Configuration["DataProtection:Certificate"] = certificate;
        builder.AddServiceDataProtection(service);
        return builder.Build();
    }
}
