using System.Net;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Domain.Entities;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Application.Features.Auth.RefreshToken;

public class RefreshTokenHandler
{
    public const string TokenReusedMessage = "Security breach: Token reused.";
    public const string TokenExpiredMessage = "Refresh token has expired. Please sign in again.";

    public static async Task<Response<RefreshTokenResponse>> Handle(
        RefreshTokenCommand request,
        IUserRepository repository,
        IJWTTokenService tokenService,
        IOptions<JWTOptions> jwtOptions,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var user = await repository.GetByRefreshToken(request.RefreshToken, ct)
                   ?? throw new UnauthorizedException("Invalid refresh token");

        user.EnsureCanAuthenticate();

        var newRefreshTokenValue = tokenService.GenerateRefreshToken();

        var rotation = user.RotateRefreshToken(
            request.RefreshToken,
            newRefreshTokenValue,
            ttl: TimeSpan.FromDays(jwtOptions.Value.RefreshTokenLifetimeDays),
            request.DeviceName,
            request.IpAddress);

        if (rotation.Token is not { } refreshToken)
        {
            if (rotation.Status == RefreshTokenRotationStatus.Invalid)
                throw new UnauthorizedException("Invalid refresh token");
            // Commit suspicious reuse revocation only for this refresh chain.
            if (rotation.Status == RefreshTokenRotationStatus.Reused)
                await unitOfWork.SaveChangesAsync(ct);
            return Response<RefreshTokenResponse>.Error(HttpStatusCode.Unauthorized,
                rotation.Status == RefreshTokenRotationStatus.Expired ? TokenExpiredMessage : TokenReusedMessage);
        }

        var newAccessToken = tokenService.GenerateAccessToken(user);
        await unitOfWork.SaveChangesAsync(ct);

        return Response<RefreshTokenResponse>.Success(new RefreshTokenResponse(
            newAccessToken,
            refreshToken.Token,
            DateTime.UtcNow.AddMinutes(jwtOptions.Value.AccessTokenLifetimeMinutes),
            refreshToken.ExpiryDate));
    }
}
