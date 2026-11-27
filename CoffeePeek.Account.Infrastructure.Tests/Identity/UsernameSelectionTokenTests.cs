using System.IdentityModel.Tokens.Jwt;
using CoffeePeek.Account.Application.Features.Auth.RefreshToken;
using CoffeePeek.Account.Application.Mapper;
using CoffeePeek.Account.Application.Features.User.GetProfile;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Infrastructure.Identity;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using Microsoft.Extensions.Options;
using Moq;

namespace CoffeePeek.Account.Infrastructure.Tests.Identity;

public sealed class UsernameSelectionTokenTests
{
    [Fact]
    public async Task ExistingRefreshFlowIssuesChosenNameWithoutReplacingAccount()
    {
        var user = User.CreateExternal("generated@example.com", "GoogleProvider", "subject");
        user.AddSession("initial-refresh", TimeSpan.FromDays(30), "test", "test");
        var options = Microsoft.Extensions.Options.Options.Create(new JWTOptions
        {
            SecretKey = "test-username-selection-secret-at-least-32-characters",
            Issuer = "test", Audience = "test", AccessTokenLifetimeMinutes = 15,
            RefreshTokenLifetimeDays = 30, RefreshTokenAbsoluteLifetimeDays = 365
        });
        var tokens = new JWTTokenService(options);
        var mapper = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions());
        Assert.True(mapper.Map<UserProfileResponse>(user).UsernameSelectionRequired);
        var oldToken = new JwtSecurityTokenHandler().ReadJwtToken(tokens.GenerateAccessToken(user));
        user.SelectUsername(Username.Create("Chosen"));
        var repository = new Mock<IUserRepository>();
        repository.Setup(r => r.GetByRefreshToken("initial-refresh", It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var response = await RefreshTokenHandler.Handle(new("initial-refresh", "test", "test"), repository.Object,
            tokens, options, Mock.Of<IUnitOfWork>(), TestContext.Current.CancellationToken);
        Assert.True(response.IsSuccess);
        var currentToken = new JwtSecurityTokenHandler().ReadJwtToken(response.Data!.AccessToken);
        Assert.Equal("generated", oldToken.Claims.Single(c => c.Type == "preferred_username").Value);
        Assert.Equal("Chosen", currentToken.Claims.Single(c => c.Type == "preferred_username").Value);
        Assert.Equal(oldToken.Subject, currentToken.Subject);
        var me = mapper.Map<UserProfileResponse>(user);
        Assert.Equal("Chosen", me.UserName);
        Assert.False(me.UsernameSelectionRequired);
    }
}
