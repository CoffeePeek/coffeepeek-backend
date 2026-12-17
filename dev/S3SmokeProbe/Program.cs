using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoffeePeek.MediaService.Services;
using Minio;
using Minio.DataModel.Args;
using Minio.DataModel.Tags;
using Minio.Exceptions;

if (args.Length != 4 || args[0] != "--config" || args[2] != "--output")
{
    Console.Error.WriteLine("Usage: S3SmokeProbe --config /protected/config.json --output /protected/browser.json");
    return 2;
}
// Reserve the private output before any network call. Never overwrite another run's signed URL.
var outputPath = Path.GetFullPath(args[3]);
if (File.Exists(outputPath) || Directory.Exists(outputPath))
{
    Console.Error.WriteLine("Output already exists; choose a fresh path.");
    return 2;
}
var outputOptions = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
if (!OperatingSystem.IsWindows()) outputOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
using var browserOutput = new FileStream(outputPath, outputOptions);
var options = JsonNode.Parse(await File.ReadAllTextAsync(args[1]))!.AsObject();
string Required(string name) => options[name]?.GetValue<string>() ?? throw new InvalidOperationException($"Missing {name}");
var endpoint = Required("endpoint").TrimEnd('/');
var bucket = Required("bucket");
if (!bucket.StartsWith("coffeepeek-", StringComparison.Ordinal) || (!bucket.Contains("test") && !bucket.Contains("smoke")))
    throw new InvalidOperationException("Only isolated CoffeePeek test/smoke buckets are permitted.");
var endpointUri = new Uri(endpoint);
if (endpointUri.Scheme != "https" || endpointUri.Host != "storage-1512.s3hoster.by")
    throw new InvalidOperationException("This isolated probe is scoped to the authorized hoster endpoint.");
var region = options["region"]?.GetValue<string>() ?? "us-east-1";
using var client = MinioClients.Create(endpoint, Required("accessKey"), Required("secretKey"), region);
using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(90) };
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
var ct = timeout.Token;
var prefix = $"sdk-smoke/{Guid.NewGuid():N}";
var original = $"{prefix}/presigned.png";
var copied = $"{prefix}/copied.png";
var uploaded = $"{prefix}/server-large.png";
var browser = $"{prefix}/browser-large.png";
var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a0uUAAAAASUVORK5CYII=");
var largePng = SyntheticPng.CreateNoise(1920, 1440);
if (largePng.Length <= 5 * 1024 * 1024 || largePng.Length > 32 * 1024 * 1024)
    throw new InvalidOperationException("Large PNG must exercise multipart within the application source limit.");
var largeHash = Convert.ToHexString(SHA256.HashData(largePng));
var checks = new List<string>();
var stage = "bucket_exists";
var success = false;
string? TagValue(Tagging tagging, string name) => tagging.Tags.TryGetValue(name, out var value) ? value : null;
async Task<string> Presign(string key) => await client.PresignedPutObjectAsync(new PresignedPutObjectArgs()
    .WithBucket(bucket).WithObject(key).WithExpiry(600)
    .WithHeaders(new Dictionary<string, string> { ["Content-Type"] = "image/png", ["x-amz-tagging"] = "is_permanent=False" }));
async Task CheckBytes(string key, byte[] expected)
{
    using var destination = new MemoryStream();
    await client.GetObjectAsync(new GetObjectArgs().WithBucket(bucket).WithObject(key)
        .WithCallbackStream((stream, token) => stream.CopyToAsync(destination, token)), ct);
    if (Convert.ToHexString(SHA256.HashData(destination.ToArray())) != Convert.ToHexString(SHA256.HashData(expected)))
        throw new InvalidOperationException("Object SHA-256 mismatch.");
    var stat = await client.StatObjectAsync(new StatObjectArgs().WithBucket(bucket).WithObject(key), ct);
    if (stat.Size != expected.Length || stat.ContentType != "image/png")
        throw new InvalidOperationException("Object size or content type mismatch.");
}
try
{
    if (!await client.BucketExistsAsync(new BucketExistsArgs().WithBucket(bucket), ct))
        throw new InvalidOperationException("Provision the isolated test bucket first.");
    checks.Add(stage);
    stage = "private_policy_audit";
    if (!await MinioClients.HasNoPolicyAsync(client, bucket, ct))
        throw new InvalidOperationException("Test bucket has a policy; refusing to remove an existing policy.");
    checks.Add(stage);
    stage = "remove_absent_policy";
    await client.RemovePolicyAsync(new RemovePolicyArgs().WithBucket(bucket), ct);
    checks.Add(stage);
    stage = "presigned_put_upload_headers";
    var signed = await Presign(original);
    using (var request = new HttpRequestMessage(HttpMethod.Put, signed))
    {
        request.Content = new ByteArrayContent(png);
        request.Content.Headers.ContentType = new("image/png");
        request.Headers.Add("x-amz-tagging", "is_permanent=False");
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"HTTP {(int)response.StatusCode}");
    }
    checks.Add(stage);
    stage = "get_head_sha256_content_type";
    await CheckBytes(original, png);
    checks.Add(stage);
    stage = "temporary_tag";
    var tags = await client.GetObjectTagsAsync(new GetObjectTagsArgs().WithBucket(bucket).WithObject(original), ct);
    if (TagValue(tags, "is_permanent") != "False")
        throw new InvalidOperationException("Temporary upload tag was not preserved.");
    checks.Add(stage);
    stage = "permanent_tag";
    await client.SetObjectTagsAsync(new SetObjectTagsArgs().WithBucket(bucket).WithObject(original)
        .WithTagging(Tagging.GetObjectTags(new Dictionary<string, string> { ["is_permanent"] = "true" })), ct);
    tags = await client.GetObjectTagsAsync(new GetObjectTagsArgs().WithBucket(bucket).WithObject(original), ct);
    if (TagValue(tags, "is_permanent") != "true")
        throw new InvalidOperationException("Permanent tag was not saved.");
    checks.Add(stage);
    stage = "copy_bytes_and_tags";
    await client.CopyObjectAsync(new CopyObjectArgs().WithBucket(bucket).WithObject(copied)
        .WithCopyObjectSource(new CopySourceObjectArgs().WithBucket(bucket).WithObject(original)), ct);
    await CheckBytes(copied, png);
    tags = await client.GetObjectTagsAsync(new GetObjectTagsArgs().WithBucket(bucket).WithObject(copied), ct);
    if (TagValue(tags, "is_permanent") != "true")
        throw new InvalidOperationException("Copy lost object tags.");
    checks.Add(stage);
    stage = "server_put_multipart_over_5mib";
    using (var stream = new MemoryStream(largePng))
        await client.PutObjectAsync(new PutObjectArgs().WithBucket(bucket).WithObject(uploaded)
            .WithStreamData(stream).WithObjectSize(largePng.Length).WithContentType("image/png"), ct);
    checks.Add(stage);
    stage = "large_get_head_sha256_content_type";
    await CheckBytes(uploaded, largePng);
    checks.Add(stage);
    stage = "anonymous_read_denied";
    using (var denied = await http.GetAsync($"{endpoint}/{bucket}/{original}", ct))
        if (denied.StatusCode != System.Net.HttpStatusCode.Forbidden)
            throw new InvalidOperationException($"Anonymous GET unexpectedly returned {(int)denied.StatusCode}.");
    checks.Add(stage);
    stage = "browser_presign";
    var browserUrl = await Presign(browser);
    var browserData = JsonSerializer.Serialize(new { bucket, key = browser, uploadUrl = browserUrl,
        contentType = "image/png", tagging = "is_permanent=False", pngBase64 = Convert.ToBase64String(largePng), sha256 = largeHash, payloadBytes = largePng.Length, width = 1920, height = 1440 });
    await browserOutput.WriteAsync(System.Text.Encoding.UTF8.GetBytes(browserData), ct);
    await browserOutput.FlushAsync(ct);
    checks.Add(stage);
    success = true;
}
catch (Exception error)
{
    // Error messages and request URLs may contain credentials/signatures. Emit only type and S3 error code.
    Console.Error.WriteLine(JsonSerializer.Serialize(new { ok = false, stage, errorType = error.GetType().Name,
        code = (error as MinioException)?.Response?.Code, completedChecks = checks }));
}
finally
{
    using var cleanupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    foreach (var key in new[] { original, copied, uploaded })
    {
        try { await client.RemoveObjectAsync(new RemoveObjectArgs().WithBucket(bucket).WithObject(key), cleanupTimeout.Token); }
        catch (Exception error) { Console.Error.WriteLine(JsonSerializer.Serialize(new { cleanup = "failed", key, errorType = error.GetType().Name })); success = false; }
    }
    if (!success)
    {
        browserOutput.Dispose();
        File.Delete(outputPath);
    }
}
Console.WriteLine(JsonSerializer.Serialize(new { ok = success, bucket, region, prefix, checks, sdk = $"Minio {typeof(MinioClient).Assembly.GetName().Version}", largePayloadBytes = largePng.Length, browserOutput = success ? args[3] : null }));
return success ? 0 : 1;
