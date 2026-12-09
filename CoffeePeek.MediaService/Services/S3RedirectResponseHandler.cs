namespace CoffeePeek.MediaService.Services;

/// <summary>Reject redirects before the SDK can treat an empty response as a successful policy read.</summary>
internal sealed class S3RedirectResponseHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        if ((int)response.StatusCode is < 300 or > 399) return response;

        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException("Storage redirects are not supported.", null, status);
    }
}
