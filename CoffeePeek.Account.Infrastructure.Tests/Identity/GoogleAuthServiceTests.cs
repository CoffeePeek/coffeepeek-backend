using CoffeePeek.Account.Infrastructure.Identity;
using CoffeePeek.Shared.Kernel.Exceptions;
using Google.Apis.Auth;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Identity;

public class GoogleAuthServiceTests
{
    private static GoogleAuthService CreateSut(string clientId, string clientSecret = "", IGoogleIdTokenValidator? validator = null)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new OAuthGoogleOptions
        {
            ClientId = clientId,
            ClientSecret = clientSecret
        });
        var clients = new Mock<IHttpClientFactory>();
        return new GoogleAuthService(options, NullLogger<GoogleAuthService>.Instance,
            validator ?? new GoogleIdTokenValidator(new GoogleSigningKeys(clients.Object, TimeProvider.System)));
    }

    [Fact]
    public void Constructor_WhenClientSecretMissing_DoesNotThrow()
    {
        var act = () => CreateSut("client-id.apps.googleusercontent.com");
        act.Should().NotThrow();
    }

    [Fact]
    public async Task ValidateIdTokenAsync_WhenClientIdMissing_ReturnsServiceUnavailable()
    {
        var sut = CreateSut("");
        var error = await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            sut.ValidateIdTokenAsync("test", TestContext.Current.CancellationToken));
        Assert.Equal(503, error.StatusCode);
    }

    [Fact]
    public async Task ValidateIdTokenAsync_WhenTokenIsGarbage_ReturnsNull()
    {
        var sut = CreateSut("770099870632-5eeebr3eqdrma4reson9mv02j4lro583.apps.googleusercontent.com");
        var result = await sut.ValidateIdTokenAsync("test", TestContext.Current.CancellationToken);
        result.Should().BeNull();
    }

    [Fact]
    public async Task CertificateTransportFailure_RetriesAndRetainsAudienceValidation()
    {
        var validator = new Mock<IGoogleIdTokenValidator>(MockBehavior.Strict);
        var payload = new GoogleJsonWebSignature.Payload { Subject = "subject" };
        validator.SetupSequence(v => v.ValidateAsync("token",
                It.Is<GoogleJsonWebSignature.ValidationSettings>(s => s.Audience.Single() == "client-id"),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("TLS EOF"))
            .ReturnsAsync(payload);
        var sut = CreateSut("client-id", validator: validator.Object);

        Assert.Same(payload, await sut.ValidateIdTokenAsync("token", TestContext.Current.CancellationToken));
        validator.Verify(v => v.ValidateAsync("token", It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task RepeatedCertificateFailure_Returns503InsteadOfInvalidToken()
    {
        var validator = new Mock<IGoogleIdTokenValidator>();
        validator.Setup(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("TLS EOF"));
        var sut = CreateSut("client-id", validator: validator.Object);

        var error = await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            sut.ValidateIdTokenAsync("private-token", TestContext.Current.CancellationToken));

        Assert.Equal(503, error.StatusCode);
        Assert.DoesNotContain("private-token", error.Message);
        validator.Verify(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidTokenIsNotRetried_BoundedDownloadTimeoutIsRetried(bool invalidToken)
    {
        var validator = new Mock<IGoogleIdTokenValidator>();
        validator.Setup(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>())).ThrowsAsync(invalidToken
                ? new InvalidJwtException("bad signature") : new TimeoutException());
        var sut = CreateSut("client-id", validator: validator.Object);

        if (invalidToken)
            Assert.Null(await sut.ValidateIdTokenAsync("token", TestContext.Current.CancellationToken));
        else
            await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
                sut.ValidateIdTokenAsync("token", TestContext.Current.CancellationToken));
        validator.Verify(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>()), Times.Exactly(invalidToken ? 1 : 3));
    }

    [Fact]
    public async Task CallerCancellation_PropagatesWithoutRetry()
    {
        using var cancelled = new CancellationTokenSource();
        var validator = new Mock<IGoogleIdTokenValidator>();
        validator.Setup(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>())).Returns(() =>
            {
                cancelled.Cancel();
                return Task.FromCanceled<GoogleJsonWebSignature.Payload>(cancelled.Token);
            });
        var sut = CreateSut("client-id", validator: validator.Object);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.ValidateIdTokenAsync("token", cancelled.Token));
        validator.Verify(v => v.ValidateAsync(It.IsAny<string>(), It.IsAny<GoogleJsonWebSignature.ValidationSettings>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
