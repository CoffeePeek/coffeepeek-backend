using CoffeePeek.Shared.Domain.PublicAddresses;
using System.Text.RegularExpressions;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Events;
using CoffeePeek.Shared.Domain.Entities;
using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public partial class User : AggregateRoot<Guid>, IPublicSlugOwner
{
    public Guid PublicAuthorId { get; private set; } = Guid.NewGuid();
    public string? PublicSlug { get; private set; }
    public long SlugRevision { get; private set; }

    public void SetPublicSlug(string slug)
    {
        CoffeePeek.Shared.Domain.PublicAddresses.PublicSlug.Validate(slug);
        if (PublicSlug == slug) return;
        PublicSlug = slug;
        SlugRevision = checked(SlugRevision + 1);
    }

    public void ClearPublicSlug()
    {
        PublicSlug = null;
        SlugRevision = 0;
    }


    public Username Username { get; private set; }
    public bool UsernameSelectionRequired { get; private set; }
    public DateTime? UsernameChangedAtUtc { get; private set; }
    public DateTime[] UsernameChangeHistoryUtc { get; private set; } = [];
    public PhoneNumber? PhoneNumber { get; private set; }

    public UserCredential Credentials { get; private set; }
    public UserStatistics Statistics { get; private set; }

    public string? About { get; private set; }
    /// <summary>Public, typed by the owner. Unrelated to the private city chosen for notifications.</summary>
    public string? City { get; private set; }
    public string? Instagram { get; private set; }
    public string? Threads { get; private set; }
    public string? Telegram { get; private set; }
    public Guid? PhotoMetadataId { get; private set; }
    public PhotoMetadata? PhotoMetadata { get; private set; }
    public bool IsSoftDelete { get; private set; }
    public bool IsBlocked { get; private set; }
    public bool AnalyticsEnabled { get; private set; } = true;
    public DateTime? AnalyticsPreferenceUpdatedAtUtc { get; private set; }

    public void SetAnalyticsEnabled(bool enabled, DateTime changedAtUtc)
    {
        AnalyticsEnabled = enabled;
        AnalyticsPreferenceUpdatedAtUtc = changedAtUtc;
    }

    private readonly List<RefreshToken> _refreshTokens = [];
    public ICollection<RefreshToken> RefreshTokens => _refreshTokens;

    private readonly IList<Role> _roles = [];
    public ICollection<Role> Roles => _roles;
    
    // ReSharper disable once UnusedMember.Local
    private User() { }

    public static User Register(string invalidEmail, string invalidUsername, string passwordHash, Role defaultRole)
    {
        Email email;
        Username userName;
        try
        {
            email = Email.Create(invalidEmail);
            userName = Username.Create(invalidUsername);
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not DomainException)
        {
            throw new DomainException("Invalid email or username");
        }
        
        if (DisposableEmailDomains.IsDisposable(email.Value))
            throw new DomainException("Disposable email addresses are not allowed.");

        var userId = Guid.NewGuid();
        var token = Guid.NewGuid().ToString("N");

        var user = new User
        {
            Id = userId,
            Username = userName,
            Credentials = UserCredential.CreateBasic(email, passwordHash, token),
            Statistics = UserStatistics.Empty()
        };

        user.AssignRole(defaultRole);

        return user;
    }

    public static User CreateExternal(string invalidEmail, string provider, string providerId, string? usernameOverride = null)
    {
        var email = Email.Create(invalidEmail);
        var userId = Guid.NewGuid();
        var username = usernameOverride is null
            ? SanitizeUsernameFromEmail(email.Value)
            : usernameOverride;
        return new User
        {
            Id = userId,
            Username = Username.Create(username),
            UsernameSelectionRequired = true,
            Credentials = UserCredential.CreateExternal(email, provider, providerId),
            Statistics = UserStatistics.Empty()
        };
    }

    private static string SanitizeUsernameFromEmail(string email)
    {
        var local = email.Split('@')[0];
        // Keep only chars valid for Username: letters, digits, dots, underscores
        var sanitized = Regex.Replace(local, @"[^\p{L}\p{Nd}._]", "");
        // Must start with a letter
        if (sanitized.Length == 0 || !char.IsLetter(sanitized[0]))
            sanitized = "user" + sanitized;
        // Enforce min/max length
        if (sanitized.Length < 3)
            sanitized = sanitized.PadRight(3, '0');
        if (sanitized.Length > 30)
            sanitized = sanitized[..30];
        return sanitized;
    }

    public RefreshToken AddSession(string token, TimeSpan ttl, string device, string ip,
        TimeSpan? absoluteLifetime = null, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (_refreshTokens.Count(t => t.IsActive) >= BusinessConstants.MaxActiveSessions)
        {
            _refreshTokens.Where(t => t.IsActive).OrderBy(t => t.CreatedAtUtc).First().Revoke();
        }

        var refreshToken = RefreshToken.Create(Id, token, ttl, device, ip,
            now.Add(absoluteLifetime ?? TimeSpan.FromDays(365)), now);
        _refreshTokens.Add(refreshToken);
        return refreshToken;
    }

    /// <summary>
    /// A short retry from the same client returns the current successor without extending its expiry.
    /// Suspicious reuse revokes only this token's descendants; expiry never affects another session.
    /// The persistence layer must compare IsRevoked when saving the rotation atomically.
    /// </summary>
    public RefreshTokenRotationResult RotateRefreshToken(
        string oldRefreshToken, string newRefreshToken, TimeSpan ttl, string device, string ip, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var existing = _refreshTokens.FirstOrDefault(t => t.Token == oldRefreshToken);
        if (existing is null)
            return new(RefreshTokenRotationStatus.Invalid);

        var chain = GetRefreshTokenChain(existing);
        var successor = chain[^1];
        if (existing.RotatedAtUtc is { } rotatedAt && now >= rotatedAt &&
            now < rotatedAt.Add(BusinessConstants.RefreshTokenReplayWindow) &&
            successor != existing && successor.IsActiveAt(now) &&
            successor.DeviceName == device && successor.IpAddress == ip)
            return new(RefreshTokenRotationStatus.Replayed, successor);

        if (existing.IsExpiredAt(now))
            return new(RefreshTokenRotationStatus.Expired);

        if (existing.IsRevoked)
        {
            RevokeRefreshTokenChain(existing);
            return new(RefreshTokenRotationStatus.Reused);
        }

        var replacement = RefreshToken.Create(Id, newRefreshToken, ttl, device, ip, existing.SessionExpiresAtUtc, now);
        existing.ReplaceWith(replacement, now);
        _refreshTokens.Add(replacement);
        return new(RefreshTokenRotationStatus.Success, replacement);
    }

    private List<RefreshToken> GetRefreshTokenChain(RefreshToken token)
    {
        var chain = new List<RefreshToken> { token };
        var visited = new HashSet<Guid> { token.Id };
        while (token.ReplacedByTokenId is { } nextId && visited.Add(nextId))
        {
            var next = _refreshTokens.FirstOrDefault(t => t.Id == nextId);
            if (next is null) break;
            chain.Add(next);
            token = next;
        }
        return chain;
    }

    private void RevokeRefreshTokenChain(RefreshToken token)
    {
        foreach (var descendant in GetRefreshTokenChain(token))
            descendant.Revoke();
    }

    public void RevokeAllSessions() => _refreshTokens.ForEach(t => t.Revoke());

    public bool RevokeSession(Guid sessionId)
    {
        var session = _refreshTokens.FirstOrDefault(t => t.Id == sessionId);
        if (session is null)
            return false;

        RevokeRefreshTokenChain(session);
        return true;
    }

    public void Logout(string tokenValue)
    {
        var token = _refreshTokens.FirstOrDefault(t => t.Token == tokenValue);
        if (token is not null)
            RevokeRefreshTokenChain(token);
    }

    public void AssignRole(Role role)
    {
        if (_roles.Any(r => r.Id == role.Id)) return;
        _roles.Add(role);
    }

    public void ReplaceRoles(Role role)
    {
        _roles.Clear();
        _roles.Add(role);
    }

    public void UpdateAbout(string about)
    {
        if (about != About)
        {
            About = about;
        }
    }

    /// <summary>For each field null keeps the current value and a blank string clears it.</summary>
    public void UpdateDetails(string? city, string? instagram, string? threads, string? telegram)
    {
        var errors = new Dictionary<string, string[]>();
        var newCity = city is null ? City : ProfileDetails.City(city, errors);
        var newInstagram = instagram is null ? Instagram : ProfileDetails.SocialName("instagram", instagram, errors);
        var newThreads = threads is null ? Threads : ProfileDetails.SocialName("threads", threads, errors);
        var newTelegram = telegram is null ? Telegram : ProfileDetails.TelegramName(telegram, errors);
        if (errors.Count > 0) throw new ValidationException("Invalid profile details.", errors);

        City = newCity;
        Instagram = newInstagram;
        Threads = newThreads;
        Telegram = newTelegram;
    }

    public void SetSoftDelete()
    {
        IsSoftDelete = true;
    }

    public void SetBlocked(bool blocked)
    {
        IsBlocked = blocked;
        if (blocked)
            RevokeAllSessions();
    }

    public void EnsureCanAuthenticate()
    {
        if (IsSoftDelete || IsBlocked)
            throw new DomainException("Account is disabled.");
    }

    public void UpdateAvatar(PhotoMetadata photoMetadata)
    {
        PhotoMetadata = photoMetadata;
        PhotoMetadataId = photoMetadata.Id;
    }
    
    public void UpdatePhoneNumber(PhoneNumber phoneNumber)
    {
        if (phoneNumber != PhoneNumber)
        {
            PhoneNumber = phoneNumber;
        }
    }
    
    public void UpdateUsername(Username userName, DateTime? nowUtc = null)
    {
        if (userName == Username)
        {
            UsernameSelectionRequired = false;
            return;
        }
        var now = nowUtc ?? DateTime.UtcNow;
        if (now.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC time is required.", nameof(nowUtc));
        var recentChanges = UsernameChangeHistoryUtc
            .Where(changed => now < changed.AddDays(BusinessConstants.UsernameChangeWindowDays))
            .ToArray();
        if (recentChanges.Length >= BusinessConstants.MaxUsernameChangesPerWeek)
        {
            var nextChangeAtUtc = recentChanges.Min().AddDays(BusinessConstants.UsernameChangeWindowDays);
            throw new ConflictException($"Username can be changed {BusinessConstants.MaxUsernameChangesPerWeek} times every {BusinessConstants.UsernameChangeWindowDays} days. Try again after {nextChangeAtUtc:O}.");
        }
        Username = userName;
        UsernameSelectionRequired = false;
        UsernameChangedAtUtc = now;
        UsernameChangeHistoryUtc = [.. recentChanges, now];
    }

    /// <summary>One explicit OAuth name selection, independent of the ordinary rename quota.</summary>
    public void SelectUsername(Username username)
    {
        if (!UsernameSelectionRequired && username != Username)
            throw new ConflictException("Username selection is already complete. Use profile editing to change it.",
                "USERNAME_SELECTION_ALREADY_COMPLETED");

        Username = username;
        UsernameSelectionRequired = false;
    }

    public void ConfirmEmail(string token)
    {
        if (Credentials.EmailConfirmed)
            throw new DomainException("Email already confirmed.");

        Credentials = Credentials.ConfirmEmail(token);
        AddDomainEvent(new EmailConfirmedInternalEvent());
    }

    public void ChangePassword(string newHash)
    {
        Credentials = Credentials.ChangePassword(newHash);
        RevokeAllSessions();
    }

    public void BeginPasswordReset()
    {
        Credentials.BeginPasswordReset();
    }

    public void ResetPassword(string token, string newHash)
    {
        Credentials = Credentials.CompletePasswordReset(token, newHash);
        RevokeAllSessions();
    }

    public void ClaimUnconfirmedByExternalProvider(string provider, string providerId)
    {
        if (Credentials.EmailConfirmed)
            throw new DomainException("Confirmed accounts cannot be claimed without explicit linking.");

        Credentials = Credentials.ClaimUnconfirmedExternal(provider, providerId);
        About = null;
        City = Instagram = Threads = Telegram = null;
        PhotoMetadata = null;
        PhotoMetadataId = null;
        RevokeAllSessions();
    }
}
