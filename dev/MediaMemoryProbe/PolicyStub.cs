using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CoffeePeek.MediaMemoryProbe;

internal sealed class PolicyStub : IAsyncDisposable
{
    public const string Bucket = "coffeepeek-test-private";
    private readonly HttpListener listener = new();
    private readonly CancellationTokenSource stopping = new();
    private readonly Task worker;
    private int requests;
    private int signedRequests;
    public string Endpoint { get; }
    public int RequestCount => Volatile.Read(ref requests);
    public int SignedRequestCount => Volatile.Read(ref signedRequests);

    public PolicyStub()
    {
        var portListener = new TcpListener(IPAddress.Loopback, 0);
        portListener.Start();
        var port = ((IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();
        Endpoint = $"http://127.0.0.1:{port}";
        listener.Prefixes.Add(Endpoint + "/");
        listener.Start();
        worker = ServeAsync();
    }

    private async Task ServeAsync()
    {
        while (!stopping.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync().WaitAsync(stopping.Token); }
            catch (Exception error) when (stopping.IsCancellationRequested
                && error is OperationCanceledException or HttpListenerException or ObjectDisposedException) { return; }
            using var response = context.Response;
            Interlocked.Increment(ref requests);
            if (context.Request.Headers["Authorization"]?.StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal) == true)
                Interlocked.Increment(ref signedRequests);
            var expected = context.Request.HttpMethod == "GET" && context.Request.Url?.AbsolutePath.TrimEnd('/') == "/" + Bucket
                && context.Request.Url.Query is "?policy" or "?policy=";
            response.StatusCode = expected ? 404 : 403;
            response.ContentType = "application/xml";
            var code = expected ? "NoSuchBucketPolicy" : "AccessDenied";
            var body = Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Error><Code>" + code
                + "</Code><Message>Synthetic offline policy response</Message><RequestId>offline</RequestId></Error>");
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body, stopping.Token);
        }
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        listener.Close();
        try { await worker; } catch (OperationCanceledException) { }
        stopping.Dispose();
    }
}
