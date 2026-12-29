using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Xml;
using Minio.Exceptions;

namespace CoffeePeek.MediaService.Services;

/// <summary>Closed, bounded audit diagnostics. Never retains exception text or storage addresses.</summary>
public sealed class StorageAuditFailure
{
    private static readonly HashSet<string> KnownS3Codes = new(StringComparer.Ordinal)
    {
        "AccessDenied", "InvalidAccessKeyId", "SignatureDoesNotMatch", "NoSuchBucket", "NoSuchBucketPolicy",
        "RequestTimeout", "SlowDown", "ServiceUnavailable", "InternalError", "InvalidToken", "ExpiredToken",
        "AuthorizationHeaderMalformed", "InvalidRequest", "MethodNotAllowed", "NotImplemented", "AllAccessDisabled"
    };

    private StorageAuditFailure(StorageAuditFailureKind kind, int? httpStatus = null, string? s3Code = null,
        SocketError? socketError = null)
    {
        Kind = kind;
        HttpStatus = httpStatus;
        S3Code = s3Code;
        SocketError = socketError;
    }

    public StorageAuditFailureKind Kind { get; }
    public int? HttpStatus { get; }
    public string? S3Code { get; }
    public SocketError? SocketError { get; }
    /// <summary>Storage could not be reached, so the audit says nothing about the policy. Everything else fails closed.</summary>
    public bool IsTransient => Kind is StorageAuditFailureKind.Timeout or StorageAuditFailureKind.Network;
    public string SafeDescription => Kind.ToString() +
        (HttpStatus is { } status ? $"; HTTP={status}" : "") +
        (S3Code is { } code ? $"; S3={code}" : "") +
        (SocketError is { } socket ? $"; Socket={socket}" : "");

    public static StorageAuditFailure Unverified { get; } = new(StorageAuditFailureKind.Unverified);
    public static StorageAuditFailure PolicyUnverified { get; } = new(StorageAuditFailureKind.PolicyUnverified);
    public static StorageAuditFailure LeaseExpired { get; } = new(StorageAuditFailureKind.LeaseExpired);

    public static StorageAuditFailure FromException(Exception error) => FromException(error, CancellationToken.None);

    public static StorageAuditFailure FromException(Exception error, CancellationToken callerCancellation)
    {
        var chain = new List<Exception>();
        for (Exception? current = error; current is not null && chain.Count < 16; current = current.InnerException)
            chain.Add(current);
        if (chain.Any(e => e is OperationCanceledException))
            return new(callerCancellation.IsCancellationRequested ? StorageAuditFailureKind.Cancelled : StorageAuditFailureKind.Timeout);
        if (chain.Any(e => e is TimeoutException))
            return new(StorageAuditFailureKind.Timeout);
        if (chain.Any(e => e is AuthenticationException || e is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }))
            return new(StorageAuditFailureKind.Tls);
        if (chain.OfType<SocketException>().FirstOrDefault() is { } network)
            return new(StorageAuditFailureKind.Network, socketError: Enum.IsDefined(network.SocketErrorCode) ? network.SocketErrorCode : System.Net.Sockets.SocketError.SocketError);
        if (chain.Any(e => e is HttpRequestException { HttpRequestError: HttpRequestError.HttpProtocolError or HttpRequestError.InvalidResponse }))
            return new(StorageAuditFailureKind.Protocol);
        if (chain.OfType<MinioException>().FirstOrDefault() is { } storage)
        {
            var code = storage.Response?.Code;
            return new(StorageAuditFailureKind.Storage, Status(storage.ServerResponse?.StatusCode),
                string.IsNullOrEmpty(code) ? null : KnownS3Codes.Contains(code) ? code : "Other");
        }
        if (chain.OfType<HttpRequestException>().FirstOrDefault() is { } http)
            return new(http.StatusCode.HasValue ? StorageAuditFailureKind.Http : StorageAuditFailureKind.Network, Status(http.StatusCode));
        if (chain.Any(e => e is XmlException or JsonException or InvalidDataException))
            return new(StorageAuditFailureKind.Protocol);
        if (chain.Any(e => e is InvalidOperationException))
            return Unverified;
        if (chain.Any(e => e is IOException))
            return new(StorageAuditFailureKind.Network);
        return new(StorageAuditFailureKind.Unknown);
    }

    private static int? Status(HttpStatusCode? status) => status is { } value && (int)value is >= 100 and <= 599 ? (int)value : null;
}
