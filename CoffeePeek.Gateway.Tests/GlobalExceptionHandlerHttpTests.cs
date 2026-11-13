using System.Net;
using System.Text.Json;
using CoffeePeek.Shared.Kernel.ErrorCodes;
using CoffeePeek.Shared.Web.Handlers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CoffeePeek.Gateway.Tests;

public sealed class GlobalExceptionHandlerHttpTests
{
    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, CommonErrorCodes.RequestTimeout)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, CommonErrorCodes.ValidationFailed)]
    public async Task RequestRejectionRetainsItsHttpStatus(HttpStatusCode status, string expectedCode)
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
        builder.Services.AddProblemDetails();

        await using var app = builder.Build();
        app.UseExceptionHandler();
        app.MapPost("/", (HttpContext _) => RejectRequest(status));
        await app.StartAsync(ct);

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var response = await client.PostAsync("/", null, ct);
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(ct);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("errorCode").GetString());
        Assert.DoesNotContain("server diagnostics", body);
    }

    private static IResult RejectRequest(HttpStatusCode status) =>
        throw new BadHttpRequestException("server diagnostics", (int)status);
}
