using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using CoffeePeek.Account.Infrastructure.Newsletter;
using CoffeePeek.Account.Application.Features.Newsletter;
using CoffeePeek.Account.Application.Features.Notifications;
using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.Contract.Dtos.Notifications;
using CoffeePeek.Gateway.Extensions;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Extensions;
using CoffeePeek.Shared.Web.Handlers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Notifications;

public sealed class NotificationsGatewayTests
{
    private const string Secret = "notifications-http-test-only-secret-at-least-32-characters";

    [Fact]
    public async Task Gateway_RequiresJwtForDevicesAndAdminRoleForCustomMessagesAndStripsForgedIdentity()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new Mock<IPushNotificationStore>();
        store.Setup(x => x.GetPreferencesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new NotificationPreferencesDto());
        store.Setup(x => x.GetInboxAsync(It.IsAny<Guid>(), null, 30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new NotificationPageDto([], null, 0));
        store.Setup(x => x.GetPushSettingsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PushSettingsDto(true));
        var cityId = Guid.NewGuid();
        var cities = new Mock<INotificationCityLookup>();
        cities.Setup(x => x.ResolveAsync("minsk", It.IsAny<CancellationToken>())).ReturnsAsync(cityId);
        cities.Setup(x => x.ResolveAsync("offline", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CoffeePeek.Shared.Kernel.Exceptions.ServiceUnavailableException("Unavailable"));
        var newsletter = new Mock<INewsletterPreferenceStore>(MockBehavior.Strict);
        var backendBuilder = Host();
        backendBuilder.Configuration["GatewayAuth:SecretKey"] = Secret;
        backendBuilder.Services.AddHeaderUserContext(backendBuilder.Configuration);
        backendBuilder.Services.AddAuthorizationBuilder().AddPolicy("Admin", p => p.RequireRole("Admin"));
        backendBuilder.Services.AddSingleton(store.Object);
        backendBuilder.Services.AddSingleton(newsletter.Object);
        var sync = new Mock<INewsletterSync>(MockBehavior.Strict);
        backendBuilder.Services.AddSingleton(sync.Object);
        var signingKey = RandomNumberGenerator.GetBytes(32);
        backendBuilder.Services.Configure<NewsletterOptions>(o =>
        {
            o.Enabled = true;
            o.WebhookSecret = "whsec_" + Convert.ToBase64String(signingKey);
        });
        backendBuilder.Services.AddSingleton(cities.Object);
        backendBuilder.Services.AddScoped<INotificationCityPreferences, NotificationCityPreferences>();
        backendBuilder.Services.AddProblemDetails();
        backendBuilder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        backendBuilder.Services.AddSingleton(Mock.Of<INotificationShopAddressLookup>());
        backendBuilder.Services.AddScoped<NotificationDestinationResolver>();
        backendBuilder.Services.AddSingleton(TimeProvider.System);
        backendBuilder.Services.AddControllers().AddApplicationPart(typeof(NotificationsController).Assembly);
        await using var backend = backendBuilder.Build();
        backend.UseExceptionHandler(); backend.UseAuthentication(); backend.UseAuthorization(); backend.MapControllers();
        await backend.StartAsync(ct);

        var gatewayBuilder = Host();
        gatewayBuilder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "gateway-smoke.json"));
        gatewayBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["GatewayAuth:SecretKey"] = Secret, ["JWTOptions:SecretKey"] = Secret,
            ["JWTOptions:Issuer"] = "push-test", ["JWTOptions:Audience"] = "push-test",
            ["JWTOptions:AccessTokenLifetimeMinutes"] = "15", ["JWTOptions:RefreshTokenLifetimeDays"] = "30"
        });
        foreach (var cluster in gatewayBuilder.Configuration.GetSection("ReverseProxy:Clusters").GetChildren())
            foreach (var destination in cluster.GetSection("Destinations").GetChildren())
                gatewayBuilder.Configuration[$"{destination.Path}:Address"] = backend.Urls.Single();
        var revoked = new Mock<IRevokedUserStore>();
        revoked.Setup(x => x.IsRevokedAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        gatewayBuilder.Services.AddSingleton(revoked.Object);
        gatewayBuilder.Services.AddGatewayAuth(gatewayBuilder.Environment, gatewayBuilder.Configuration);
        gatewayBuilder.Services.AddServiceDiscovery();
        gatewayBuilder.Services.AddGatewayRateLimiting().AddGatewayProxy(gatewayBuilder.Configuration);
        await using var gateway = gatewayBuilder.Build();
        gateway.UseAuthentication(); gateway.UseAuthorization(); gateway.UseRateLimiter(); gateway.MapReverseProxy();
        await gateway.StartAsync(ct);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(gateway.Urls.Single()) };
            await CheckNewsletterWebhookAsync(client, sync, signingKey, ct);
            const string root = "/api/v1/me/notifications";
            using var anonymousNewsletter = await client.GetAsync(root + "/newsletter", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousNewsletter.StatusCode);
            using var anonymousNewsletterPut = await client.PutAsJsonAsync(root + "/newsletter", new { enabled = true }, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousNewsletterPut.StatusCode);
            using var anonymous = await client.GetAsync(root + "/preferences", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var anonymousCity = await client.PutAsJsonAsync(root + "/city", new { citySlug = "minsk" }, ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousCity.StatusCode);
            var notificationId = Guid.NewGuid();
            var changeId = Guid.NewGuid();
            using var anonymousDestination = await client.GetAsync(root + $"/{notificationId}/destination", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymousDestination.StatusCode);
            var userId = Guid.NewGuid();
            store.Setup(x => x.GetNotificationAsync(userId, notificationId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new NotificationDto(notificationId, "CorrectionModeration", "Title", "Body",
                    DateTime.UtcNow, null, "ShopChange", changeId, "Approved"));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId, "User"));
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserId, Guid.NewGuid().ToString());
            client.DefaultRequestHeaders.Add(GatewayHeaderConsts.XUserRole, "Admin");
            var currentRevision = new string('A', 64);
            var nextRevision = new string('B', 64);
            newsletter.Setup(x => x.GetAsync(userId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new NewsletterPreference(true, "pending_confirmation", currentRevision));
            newsletter.Setup(x => x.SetAsync(userId, false, currentRevision, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new NewsletterPreference(false, "unsubscribed", nextRevision));
            using var newsletterGet = await client.GetAsync(root + "/newsletter", ct);
            Assert.Equal(HttpStatusCode.OK, newsletterGet.StatusCode);
            Assert.True(newsletterGet.Headers.CacheControl?.NoStore == true);
            Assert.Equal(new NewsletterPreference(true, "pending_confirmation", currentRevision),
                await newsletterGet.Content.ReadFromJsonAsync<NewsletterPreference>(ct));
            using var newsletterPut = await client.PutAsJsonAsync(root + "/newsletter", new { enabled = false, revision = currentRevision }, ct);
            Assert.Equal(HttpStatusCode.OK, newsletterPut.StatusCode);
            Assert.Equal(new NewsletterPreference(false, "unsubscribed", nextRevision),
                await newsletterPut.Content.ReadFromJsonAsync<NewsletterPreference>(ct));
            using var missingNewsletterValue = await client.PutAsJsonAsync(root + "/newsletter", new { }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missingNewsletterValue.StatusCode);
            using var missingRevision = await client.PutAsJsonAsync(root + "/newsletter", new { enabled = true }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
            newsletter.Verify(x => x.GetAsync(userId, It.IsAny<CancellationToken>()), Times.Once);
            newsletter.Verify(x => x.SetAsync(userId, false, currentRevision, It.IsAny<CancellationToken>()), Times.Once);
            newsletter.VerifyNoOtherCalls();
            using var inbox = await client.GetAsync(root, ct);
            Assert.Equal(HttpStatusCode.OK, inbox.StatusCode);
            store.Verify(x => x.GetInboxAsync(userId, null, 30, It.IsAny<CancellationToken>()), Times.Once);
            using var destinationResponse = await client.GetAsync(root + $"/{notificationId}/destination", ct);
            Assert.Equal(HttpStatusCode.OK, destinationResponse.StatusCode);
            Assert.Equal(new NotificationDestinationDto("ShopChange", changeId.ToString("D")),
                await destinationResponse.Content.ReadFromJsonAsync<NotificationDestinationDto>(ct));
            store.Verify(x => x.GetNotificationAsync(userId, notificationId, It.IsAny<CancellationToken>()), Times.Once);
            using var push = await client.PutAsJsonAsync(root + "/push", new { enabled = false }, ct);
            Assert.Equal(HttpStatusCode.NoContent, push.StatusCode);
            store.Verify(x => x.SetPushEnabledAsync(userId, false, It.IsAny<CancellationToken>()), Times.Once);
            using var missingPushValue = await client.PutAsJsonAsync(root + "/push", new { }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missingPushValue.StatusCode);
            using var citySaved = await client.PutAsJsonAsync(root + "/city", new { citySlug = "minsk" }, ct);
            Assert.Equal(HttpStatusCode.NoContent, citySaved.StatusCode);
            store.Verify(x => x.SetCityAsync(userId, cityId, It.IsAny<CancellationToken>()), Times.Once);
            using var cityCleared = await client.PutAsJsonAsync(root + "/city", new { citySlug = (string?)null }, ct);
            Assert.Equal(HttpStatusCode.NoContent, cityCleared.StatusCode);
            store.Verify(x => x.SetCityAsync(userId, null, It.IsAny<CancellationToken>()), Times.Once);
            using var missingCityValue = await client.PutAsJsonAsync(root + "/city", new { }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missingCityValue.StatusCode);
            using var invalidCity = await client.PutAsJsonAsync(root + "/city", new { citySlug = "bad/path" }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, invalidCity.StatusCode);
            using var unknownCity = await client.PutAsJsonAsync(root + "/city", new { citySlug = "missing" }, ct);
            Assert.Equal(HttpStatusCode.NotFound, unknownCity.StatusCode);
            using var unavailableCity = await client.PutAsJsonAsync(root + "/city", new { citySlug = "offline" }, ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailableCity.StatusCode);
            store.Verify(x => x.SetCityAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
            var readId = Guid.NewGuid();
            using var read = await client.PutAsync(root + "/" + readId + "/read", null, ct);
            Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
            store.Verify(x => x.MarkReadAsync(userId, readId, It.IsAny<CancellationToken>()), Times.Once);
            using var readAll = await client.PutAsJsonAsync(root + "/read", new { throughId = readId }, ct);
            Assert.Equal(HttpStatusCode.NoContent, readAll.StatusCode);
            store.Verify(x => x.MarkAllReadAsync(userId, readId, It.IsAny<CancellationToken>()), Times.Once);
            var installation = Guid.NewGuid();
            using var registered = await client.PutAsJsonAsync(root + "/devices/" + installation, new { token = "fcm-token" }, ct);
            Assert.Equal(HttpStatusCode.NoContent, registered.StatusCode);
            store.Verify(x => x.RegisterDeviceAsync(userId, installation, "fcm-token", It.IsAny<CancellationToken>()), Times.Once);
            using var activity = await client.PostAsync(root + "/activity", null, ct);
            Assert.Equal(HttpStatusCode.NoContent, activity.StatusCode);
            store.Verify(x => x.RecordActivityAsync(userId, It.IsAny<DateTime>(), false, It.IsAny<CancellationToken>()), Times.Once);
            using var preferences = await client.GetAsync(root + "/preferences", ct);
            Assert.Equal(HttpStatusCode.OK, preferences.StatusCode);
            using var missingToken = await client.PutAsJsonAsync(root + "/devices/" + installation, new { }, ct);
            Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
            var id = Guid.NewGuid();
            var message = new { userId, title = "Title", body = "Body" };
            using var denied = await client.PutAsJsonAsync("/api/admin/notifications/" + id, message, ct);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var templatesDenied = await client.GetAsync("/api/admin/notifications/templates", ct);
            Assert.Equal(HttpStatusCode.Forbidden, templatesDenied.StatusCode);
            using var broadcastDenied = await client.PutAsJsonAsync("/api/admin/notifications/broadcasts/" + id,
                new { title = "News", body = "Message" }, ct);
            Assert.Equal(HttpStatusCode.Forbidden, broadcastDenied.StatusCode);
            store.Verify(x => x.EnqueueBroadcastAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId, "Admin"));
            using var broadcastAccepted = await client.PutAsJsonAsync("/api/admin/notifications/broadcasts/" + id,
                new { title = "News", body = "Message" }, ct);
            Assert.Equal(HttpStatusCode.Accepted, broadcastAccepted.StatusCode);
            store.Verify(x => x.EnqueueBroadcastAsync(id, userId, "News", "Message", It.IsAny<CancellationToken>()), Times.Once);
            using var accepted = await client.PutAsJsonAsync("/api/admin/notifications/" + id, message, ct);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var templateSaved = await client.PutAsJsonAsync("/api/admin/notifications/templates/Moderation",
                new { title = "Решение: {status}", body = "Проверка {subject} завершена" }, ct);
            Assert.Equal(HttpStatusCode.NoContent, templateSaved.StatusCode);
            store.Verify(x => x.SetTemplateAsync(It.Is<PushNotificationTemplate>(t => t.Category == PushNotificationCategory.Moderation
                && t.UpdatedByUserId == userId), It.IsAny<CancellationToken>()), Times.Once);
            store.Verify(x => x.EnqueueAsync(It.Is<PushNotification>(n => n.Id == id && n.UserId == userId
                && n.CreatedByUserId == userId && n.Category == PushNotificationCategory.Custom), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally { await gateway.StopAsync(ct); await backend.StopAsync(ct); }
    }

    private static async Task CheckNewsletterWebhookAsync(HttpClient client, Mock<INewsletterSync> sync,
        byte[] key, CancellationToken ct)
    {
        const string endpoint = "/api/v1/webhooks/resend/newsletter";
        const string address = "notice@example.invalid";
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        sync.Setup(s => s.SuppressAsync(id, address, now, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        async Task<HttpStatusCode> Post(bool muted, int age, bool tamper)
        {
            var json = JsonSerializer.Serialize(new { type = "contact.updated", created_at = now,
                data = new { id, email = address, unsubscribed = muted } });
            var ts = now.AddSeconds(-age).ToUnixTimeSeconds().ToString();
            var signature = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"msg_test.{ts}.{json}"));
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Add("svix-id", "msg_test");
            request.Headers.Add("svix-timestamp", ts);
            request.Headers.Add("svix-signature", "v1,obsolete v1," + Convert.ToBase64String(signature));
            request.Content = new StringContent(tamper ? json + " " : json, Encoding.UTF8, "application/json");
            using var result = await client.SendAsync(request, ct);
            return result.StatusCode;
        }
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(true, 301, false));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(true, -600, false));
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(true, 0, true));
        Assert.Equal(HttpStatusCode.NoContent, await Post(false, 0, false));
        Assert.Equal(HttpStatusCode.NoContent, await Post(true, 0, false));
        sync.Verify(s => s.SuppressAsync(id, address, now, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static WebApplicationBuilder Host()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        return builder;
    }

    private static string Token(Guid userId, string role) => new JwtSecurityTokenHandler().WriteToken(
        new JwtSecurityToken("push-test", "push-test", [new Claim("sub", userId.ToString()), new Claim("role", role)],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Secret)), SecurityAlgorithms.HmacSha256)));
}
