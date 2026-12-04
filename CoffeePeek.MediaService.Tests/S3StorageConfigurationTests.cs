using System.ComponentModel.DataAnnotations;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.MediaService.Tests;

/// <summary>Exercise the real SDK signer offline to protect existing uploads during S3 endpoint changes.</summary>
public class S3StorageConfigurationTests
{
    [Theory]
    [InlineData("https://storage.example.test", "https://media.example.test", "storage.example.test")]
    [InlineData(null, "https://media.example.test", "media.example.test")]
    [InlineData("", "https://media.example.test", "media.example.test")]
    [InlineData("  ", "https://media.example.test", "media.example.test")]
    [InlineData(null, "", "minio.internal.test")]
    [InlineData("", "  ", "minio.internal.test")]
    public async Task BrowserUploadEndpointPreservesPublicAndInternalFallbacks(
        string? uploadEndpoint, string publicEndpoint, string expectedHost)
    {
        var storage = CreateOptions(uploadEndpoint);
        using var service = new MinIOStorageService(Options.Create(storage),
            Options.Create(new MediaPublicUrlOptions { PublicEndpoint = publicEndpoint }));

        var upload = await service.GetPresignedUploadUrl("photo.png", "image/png", BucketType.Shop,
            TestContext.Current.CancellationToken);
        var address = new Uri(upload.Url);
        // Inspect only bounded URL components; assertion failures must not print signed URLs.
        Assert.Equal(expectedHost, address.Host);
        Assert.Equal($"/{storage.ShopBucketName}/{upload.StorageKey}", address.AbsolutePath);
        Assert.EndsWith(".png", upload.StorageKey);
    }

    [Theory]
    [InlineData("us-east-1")]
    [InlineData("test-signing-region")]
    public async Task UploadSignatureUsesConfiguredRegionAndExpiry(string region)
    {
        var storage = CreateOptions("https://storage.example.test");
        storage.Region = region;
        using var service = new MinIOStorageService(Options.Create(storage),
            Options.Create(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example.test" }));

        var upload = await service.GetPresignedUploadUrl("photo.png", "image/png", BucketType.Shop,
            TestContext.Current.CancellationToken);
        var query = ParseQuery(new Uri(upload.Url));
        var credentialScope = query["X-Amz-Credential"].Split('/');
        Assert.Equal(region, credentialScope[2]);
        Assert.Equal("s3", credentialScope[3]);
        var signedHeaders = query["X-Amz-SignedHeaders"].Split(';');
        Assert.Contains("host", signedHeaders);
        // Metadata headers are exercised by the isolated live upload probe; do not assume SDK header binding here.
        Assert.Equal("AWS4-HMAC-SHA256", query["X-Amz-Algorithm"]);
        Assert.Equal("600", query["X-Amz-Expires"]);
    }

    [Fact]
    public void DefaultsKeepExistingMinioSigningRegion()
    {
        var options = new MinIOOptions();
        Assert.Equal("us-east-1", options.Region);
        Assert.Null(options.UploadEndpoint);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void RegionCannotBeEmpty(string? region)
    {
        var options = CreateOptions(null);
        options.Region = region!;
        var results = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(options, new ValidationContext(options), results, true));
        Assert.Contains(results, result => result.MemberNames.Contains(nameof(MinIOOptions.Region)));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("http://localhost:9000", true)]
    [InlineData("https://storage.example.test", true)]
    [InlineData("storage.example.test", false)]
    [InlineData("ftp://storage.example.test", false)]
    public void OptionalUploadEndpointMustUseHttp(string? endpoint, bool expectedValid)
    {
        var options = CreateOptions(endpoint);
        Assert.Equal(expectedValid, Validator.TryValidateObject(options, new ValidationContext(options), [], true));
    }

    private static MinIOOptions CreateOptions(string? uploadEndpoint) => new()
    {
        Endpoint = "http://minio.internal.test:9000",
        UploadEndpoint = uploadEndpoint,
        AccessKey = "test-access",
        SecretKey = "test-secret",
        ShopBucketName = "coffeepeek-test-shops",
        UserBucketName = "coffeepeek-test-avatars"
    };

    private static Dictionary<string, string> ParseQuery(Uri address) => address.Query.TrimStart('?').Split('&')
        .Select(part => part.Split('=', 2))
        .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));
}
