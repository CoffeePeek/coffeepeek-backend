using System.ComponentModel.DataAnnotations;
using CoffeePeek.Shared.Kernel.Options;

namespace CoffeePeek.MediaService.Configuration;

public class MinIOOptions
{
    public string UserBucketName { get; set; } = null!;
    public string ShopBucketName { get; set; } = null!;
    public string CheckInBucketName { get; set; } = "coffeepeek.checkins";
    public string Endpoint { get; set; } = null!;

    /// <summary>SigV4 signing region; the default preserves existing MinIO deployments.</summary>
    [Required]
    public string Region { get; set; } = "us-east-1";

    /// <summary>Optional browser-reachable S3 endpoint for presigned uploads, separate from public image URLs.</summary>
    [OptionalHttpUrl]
    public string? UploadEndpoint { get; set; }

    public string SecretKey { get; set; } = null!;
    public string AccessKey { get; set; } = null!;
}
