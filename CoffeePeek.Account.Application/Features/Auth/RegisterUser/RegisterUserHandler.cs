using CoffeePeek.Account.Application.Common;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Features.Auth.Login;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Account.Domain.Services;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Auth.Options;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.Extensions.Options;

namespace CoffeePeek.Account.Application.Features.Auth.RegisterUser;

public static class RegisterUserHandler
{
    public static async Task<Response<LoginResponse>> Handle(
        RegisterUserCommand request,
        IQueryUserRepository userRepository,
        IRoleRepository roleRepository,
        IPasswordHasherService passwordHasher,
        IJWTTokenService jwtTokenService,
        IOptions<JWTOptions> jwtOptions,
        EmailExistenceFilter emailExistenceFilter,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (!await userRepository.IsEmailUnique(request.Email, ct))
            throw new DomainException("Email already exists");

        if (!await userRepository.IsUsernameUnique(request.UserName, ct))
            throw new DomainException("Username already exists");

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            throw new DomainException("Password must be at least 8 characters long");

        var passwordHash = passwordHasher.HashPassword(request.Password);
        var defaultRole = await roleRepository.GetRoleAsync(RoleConsts.User)
                          ?? throw new DomainException("Default role not found");

        var user = Domain.Entities.UserAggregate.User.Register(
            request.Email,
            request.UserName,
            passwordHash,
            defaultRole);

        if (request.AnalyticsEnabled is { } analyticsEnabled)
            user.SetAnalyticsEnabled(analyticsEnabled, DateTime.UtcNow);

        // Only a new account can record a signup choice. The existing sync worker
        // requires both explicit consent and a confirmed address before enrollment.
        if (request.NewsletterConsent is { } consent)
            user.SetNewsletterPreference(consent, DateTime.UtcNow);

        var accessToken = jwtTokenService.GenerateAccessToken(user);
        var refreshToken = jwtTokenService.GenerateRefreshToken();
        var session = user.AddSession(
            refreshToken,
            ttl: TimeSpan.FromDays(jwtOptions.Value.RefreshTokenLifetimeDays),
            request.DeviceName,
            request.IpAddress,
            absoluteLifetime: TimeSpan.FromDays(jwtOptions.Value.RefreshTokenAbsoluteLifetimeDays));

        userRepository.Add(user, ct);
        emailExistenceFilter.Add(request.Email);

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (ConflictException)
        {
            // Race condition: two concurrent registrations with the same email.
            throw new DomainException("Email already exists");
        }

        return Response<LoginResponse>.Success(new LoginResponse(
            accessToken,
            refreshToken,
            DateTime.UtcNow.AddMinutes(jwtOptions.Value.AccessTokenLifetimeMinutes),
            session.ExpiryDate));
    }
}
