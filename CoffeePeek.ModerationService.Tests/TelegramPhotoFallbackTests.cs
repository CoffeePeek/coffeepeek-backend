using System.Net;
using CoffeePeek.Moderation.Infrastructure.Notifications;
using CoffeePeek.Shared.Auth.Options;
using Microsoft.Extensions.Options;

namespace CoffeePeek.ModerationService.Tests;

public sealed class TelegramPhotoFallbackTests
{
    [Theory]
    [InlineData("IMAGE_PROCESS_FAILED")]
    [InlineData("PHOTO_INVALID_DIMENSIONS")]
    public async Task ImageProcessingRejection_SendsOriginalBytesAsDocument(string reason)
    {
        var handler = new PhotoHandler(HttpStatusCode.BadRequest, reason);
        using var http = new HttpClient(handler) { BaseAddress = new("https://api.telegram.org/") };
        using var photo = new MemoryStream([1, 2, 3, 4]);

        await Client(http).SendPhotoAsync(photo, "original.png", "image/png", 1, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { "sendPhoto", "sendDocument" }, handler.Methods);
        Assert.Equal(new[] { "photo", "document" }, handler.Fields);
        Assert.All(handler.Bytes, bytes => Assert.Equal(new byte[] { 1, 2, 3, 4 }, bytes));
        Assert.All(handler.FileNames, name => Assert.Equal("original.png", name));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "chat not found")]
    [InlineData(HttpStatusCode.TooManyRequests, "retry later")]
    [InlineData(HttpStatusCode.BadGateway, "unavailable")]
    public async Task OtherErrors_AreNotHiddenByDocumentFallback(HttpStatusCode status, string reason)
    {
        var handler = new PhotoHandler(status, reason);
        using var http = new HttpClient(handler) { BaseAddress = new("https://api.telegram.org/") };
        using var photo = new MemoryStream([1]);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => Client(http)
            .SendPhotoAsync(photo, "photo.jpg", "image/jpeg", 1, TestContext.Current.CancellationToken));

        Assert.Equal(status, error.StatusCode);
        Assert.Equal("sendPhoto", Assert.Single(handler.Methods));
    }

    private static TelegramModerationClient Client(HttpClient http) => new(http,
        Options.Create(new TelegramModerationOptions { BotToken = "test-token", ChatId = "123" }),
        new StubModerationReviewRepository(),
        new TelegramCheckInPhotoClient(new HttpClient(), Options.Create(new GatewayAuthOptions())));

    private sealed class PhotoHandler(HttpStatusCode firstStatus, string reason) : HttpMessageHandler
    {
        public List<string> Methods { get; } = [];
        public List<string> Fields { get; } = [];
        public List<string> FileNames { get; } = [];
        public List<byte[]> Bytes { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Methods.Add(request.RequestUri!.Segments[^1]);
            var file = Assert.Single(Assert.IsType<MultipartFormDataContent>(request.Content)
                .Where(part => part.Headers.ContentDisposition?.FileName is not null));
            Fields.Add(file.Headers.ContentDisposition!.Name!.Trim('"'));
            FileNames.Add(file.Headers.ContentDisposition!.FileName!.Trim('"'));
            Bytes.Add(await file.ReadAsByteArrayAsync(ct));
            return Methods.Count == 1
                ? new(firstStatus) { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(new { ok = false, description = reason })) }
                : new(HttpStatusCode.OK) { Content = new StringContent("{\"ok\":true,\"result\":{\"message_id\":42,\"chat\":{\"id\":123}}}") };
        }
    }
}
