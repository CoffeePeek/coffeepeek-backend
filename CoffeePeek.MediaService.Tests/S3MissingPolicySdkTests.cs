using System.Net;
using System.Net.Sockets;
using System.Text;
using CoffeePeek.MediaService.Services;
using Minio;
using Minio.DataModel.Args;
using Minio.Exceptions;

namespace CoffeePeek.MediaService.Tests;

[Collection("S3 policy SDK memory")]
public sealed class S3MissingPolicySdkTests
{
    private const string Bucket = "coffeepeek-test-private";
    private const string Missing = "<?xml version=\"1.0\"?>\n<Error><Code>NoSuchBucketPolicy</Code><Message>offline</Message><RequestId>offline</RequestId></Error>";

    [Fact]
    public async Task RepeatedExpectedPolicyErrorsPreserve404WithoutGeneratingAssemblies()
    {
        var signed = 0;
        using var http = Transport((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("?policy=", request.RequestUri!.Query);
            Assert.True(request.Headers.TryGetValues("Authorization", out var auth)
                && auth.Single().StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal));
            signed++;
            return Task.FromResult(Response(HttpStatusCode.NotFound, Missing));
        });
        using var client = Client(http);
        var ct = TestContext.Current.CancellationToken;
        for (var index = 0; index < 5; index++) Assert.True(await MinioClients.HasNoPolicyAsync(client, Bucket, ct));
        var before = DynamicAssemblyCount();
        for (var index = 0; index < 200; index++) Assert.True(await MinioClients.HasNoPolicyAsync(client, Bucket, ct));
        var error = await Assert.ThrowsAsync<ErrorResponseException>(() => client.GetPolicyAsync(new GetPolicyArgs().WithBucket(Bucket), ct));
        Assert.Equal(HttpStatusCode.NotFound, error.ServerResponse.StatusCode);
        Assert.Equal("NoSuchBucketPolicy", error.Response.Code);
        Assert.Equal("offline", error.Response.RequestId);
        Assert.Equal(Missing, error.ServerResponse.Content);
        Assert.Equal(before, DynamicAssemblyCount());
        Assert.Equal(206, signed);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("{\"Statement\":[]}", true)]
    [InlineData("{\"Statement\":[{\"Effect\":\"Allow\",\"Principal\":\"*\",\"Action\":\"s3:GetObject\",\"Resource\":\"*\"}]}", false)]
    [InlineData("{\"Statement\":[{\"Effect\":\"Deny\",\"Action\":\"s3:GetObject\",\"Resource\":\"*\"}]}", false)]
    public async Task ExistingPolicyResponsesKeepOriginalStrictPrivacyRule(string policy, bool expected)
    {
        using var http = Transport((_, _) => Task.FromResult(Response(HttpStatusCode.OK, policy)));
        using var client = Client(http);
        Assert.Equal(expected, await MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(403, "AccessDenied")]
    [InlineData(403, "NoSuchBucketPolicy")]
    [InlineData(500, "InternalError")]
    [InlineData(404, "NoSuchBucket")]
    public async Task PermissionServerAndMissingBucketErrorsCannotBecomePrivate(int status, string code)
    {
        var body = $"<Error><Code>{code}</Code><Message>offline</Message><BucketName>{Bucket}</BucketName></Error>";
        using var http = Transport((_, _) => Task.FromResult(Response((HttpStatusCode)status, body)));
        using var client = Client(http);
        var error = await Assert.ThrowsAnyAsync<MinioException>(() => MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
        if (code == "NoSuchBucket") Assert.IsType<BucketNotFoundException>(error);
        else Assert.Equal(code, error.Response.Code);
    }

    [Fact]
    public async Task CancellationAndNetworkFailuresAreNotHiddenByTheAdapter()
    {
        using (var http = Transport(async (_, ct) => { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return Response(HttpStatusCode.OK, ""); }))
        using (var client = Client(http))
        using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            deadline.CancelAfter(TimeSpan.FromMilliseconds(50));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MinioClients.HasNoPolicyAsync(client, Bucket, deadline.Token));
        }
        using (var http = Transport((_, _) => throw new HttpRequestException("offline", new SocketException((int)SocketError.TryAgain))))
        using (var client = Client(http))
            await Assert.ThrowsAsync<HttpRequestException>(() => MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("<Error><Code>NoSuchBucketPolicy</Code>")]
    [InlineData("<!DOCTYPE Error [<!ENTITY x SYSTEM 'file:///does-not-exist'>]><Error><Code>NoSuchBucketPolicy</Code><Message>&x;</Message></Error>")]
    [InlineData("<Error xmlns='urn:unexpected'><Code>NoSuchBucketPolicy</Code></Error>")]
    [InlineData("<Error><Code>NoSuchBucketPolicy</Code><Code>AccessDenied</Code></Error>")]
    [InlineData("<NotAnError><Code>NoSuchBucketPolicy</Code></NotAnError>")]
    public async Task MalformedDtdUnexpectedNamespaceAndAmbiguousErrorsFailClosed(string body)
    {
        using var http = Transport((_, _) => Task.FromResult(Response(HttpStatusCode.NotFound, body)));
        using var client = Client(http);
        await Assert.ThrowsAnyAsync<Exception>(() => MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Oversized404BodiesAreBoundedForKnownAndUnknownLength(bool unknownLength)
    {
        var bytes = Encoding.UTF8.GetBytes("<Error><Code>NoSuchBucketPolicy</Code><Message>" + new string('x', S3MissingPolicyResponseHandler.MaximumErrorBytes) + "</Message></Error>");
        using var http = Transport((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = unknownLength ? new StreamContent(new NonSeekableStream(bytes)) : new ByteArrayContent(bytes)
        }));
        using var client = Client(http);
        await Assert.ThrowsAnyAsync<Exception>(() => MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("GET", "http://storage.test/bucket/object?policy")]
    [InlineData("GET", "http://storage.test/bucket?policy=&other=1")]
    [InlineData("POST", "http://storage.test/bucket?policy")]
    public async Task OtherRequestsRetainTheirUnmodifiedResponses(string method, string address)
    {
        using var http = Transport((_, _) => Task.FromResult(Response(HttpStatusCode.NotFound, Missing)));
        using var request = new HttpRequestMessage(new HttpMethod(method), address);
        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(Missing, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task StandardS3NamespaceIsAlsoAConfirmedMissingPolicy()
    {
        const string body = "<Error xmlns='http://s3.amazonaws.com/doc/2006-03-01/'><Code>NoSuchBucketPolicy</Code></Error>";
        using var http = Transport((_, _) => Task.FromResult(Response(HttpStatusCode.NotFound, body)));
        using var client = Client(http);
        Assert.True(await MinioClients.HasNoPolicyAsync(client, Bucket, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task FactoryOwnsItsTransportAndPreservesSdkTimeout()
    {
        var client = MinioClients.Create("http://storage.test:9000", "offline-access", "offline-secret");
        Assert.True(client.Config.DisposeHttpClient);
        Assert.Equal(TimeSpan.FromMinutes(30), client.Config.HttpClient.Timeout);
        client.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.Config.HttpClient.GetAsync("http://storage.test:9000", TestContext.Current.CancellationToken));
    }

    private static int DynamicAssemblyCount() => AppDomain.CurrentDomain.GetAssemblies().Count(assembly => assembly.IsDynamic);
    private static IMinioClient Client(HttpClient http) => new MinioClient().WithEndpoint("storage.test:9000")
        .WithCredentials("offline-access", "offline-secret").WithRegion("us-east-1").WithHttpClient(http).WithSSL(false).Build();
    private static HttpClient Transport(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new S3MissingPolicyResponseHandler(new Handler(send)));
    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/xml")
    };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }

    private sealed class NonSeekableStream(byte[] bytes) : Stream
    {
        private readonly MemoryStream inner = new(bytes, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
