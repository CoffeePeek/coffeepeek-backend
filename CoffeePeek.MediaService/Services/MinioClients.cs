using System.Text.Json.Nodes;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;

namespace CoffeePeek.MediaService.Services;

internal static class MinioClients
{
    // An explicit region keeps GetObject-only identities from needing bucket-location requests.
    public static IMinioClient Create(string endpoint, string accessKey, string secretKey, string region = "us-east-1")
    {
        var uri = new Uri(endpoint);
        return new MinioClient().WithEndpoint(uri).WithCredentials(accessKey, secretKey)
            .WithRegion(region).WithSSL(uri.Scheme == Uri.UriSchemeHttps).Build();
    }

    /// <summary>Provisioning removes all bucket policies. Any unexpected policy needs operator inspection.</summary>
    public static async Task<bool> HasNoPolicyAsync(IMinioClient client, string bucket, CancellationToken ct)
    {
        string? policy;
        try { policy = await client.GetPolicyAsync(new GetPolicyArgs().WithBucket(bucket), ct); }
        catch (MinioException error) when (error.Response?.Code == "NoSuchBucketPolicy") { return true; }
        return string.IsNullOrWhiteSpace(policy) || JsonNode.Parse(policy)?["Statement"] is JsonArray { Count: 0 };
    }
}
