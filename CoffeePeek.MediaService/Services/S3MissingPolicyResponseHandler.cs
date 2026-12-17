using System.Net;
using System.Xml;
using System.Xml.Linq;
using Minio.DataModel.Result;
using Minio.Exceptions;

namespace CoffeePeek.MediaService.Services;

/// <summary>
/// Avoid Minio 7's uncached XML serializers only for the normal missing-policy response.
/// Keep real HTTP status/error identity; every other response retains SDK error handling.
/// </summary>
internal sealed class S3MissingPolicyResponseHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    internal const int MaximumErrorBytes = 64 * 1024;
    private const string S3Namespace = "http://s3.amazonaws.com/doc/2006-03-01/";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.NotFound || request.Method != HttpMethod.Get
            || request.RequestUri is not { } address || address.Query is not ("?policy" or "?policy=")
            || address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length != 1)
            return response;
        try
        {
            if (response.Content.Headers.ContentLength > MaximumErrorBytes)
                throw new InvalidDataException("Storage policy error response exceeds the safe size limit.");
            await response.Content.LoadIntoBufferAsync(MaximumErrorBytes, ct);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0) return response;
            var error = ReadMissingPolicy(bytes);
            if (error is null) return response;
            // Constructing the existing SDK exception captures bounded response content before disposal.
            // The real 404 remains inspectable; do not turn an error into a synthetic HTTP 200.
            throw new ErrorResponseException(error, new ResponseResult(request, response));
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static ErrorResponse? ReadMissingPolicy(byte[] body)
    {
        using var stream = new MemoryStream(body, writable: false);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumErrorBytes,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        });
        var root = XDocument.Load(reader).Root;
        if (root is null || root.Name.LocalName != "Error"
            || root.Name.NamespaceName is not ("" or S3Namespace))
            throw new InvalidDataException("Unexpected storage policy error document.");
        var ns = root.Name.Namespace;
        var codes = root.Elements(ns + "Code").ToArray();
        if (codes.Length != 1 || codes[0].HasElements)
            throw new InvalidDataException("Ambiguous storage policy error code.");
        if (codes[0].Value != "NoSuchBucketPolicy") return null;
        string? Value(string name) => root.Element(ns + name)?.Value;
        return new ErrorResponse
        {
            Code = "NoSuchBucketPolicy", Message = Value("Message"), RequestId = Value("RequestId"),
            HostId = Value("HostId"), Resource = Value("Resource"), BucketName = Value("BucketName"),
            Key = Value("Key"), VersionId = Value("VersionId"), BucketRegion = Value("BucketRegion"),
            DeleteMarker = bool.TryParse(Value("DeleteMarker"), out var deleted) && deleted
        };
    }
}
