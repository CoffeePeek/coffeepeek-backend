using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Entities;

namespace CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate;

public partial class CheckIn
{
    public void AddPhotos(IEnumerable<CheckInPhoto> photos)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(photos);
        var additions = photos.ToArray();
        if (additions.Length == 0) return;
        if (_shopPhotos.Count(p => p.Id != DrinkPhotoId && p.Id != ShelfBagPhotoId) + additions.Length > BusinessConstants.MaxCheckInPhotos
            || additions.Any(p => p == null || p.OwnerId != UserId
                || p.CanonicalCheckInId != Guid.Empty && p.CanonicalCheckInId != Id))
            throw new DomainException("Check-in photos must belong to the author and cannot be shared or exceed five.");
        var all = _shopPhotos.Concat(additions).ToArray();
        if (all.Select(p => p.Id).Distinct().Count() != all.Length
            || all.Select(p => p.StorageKey).Distinct(StringComparer.Ordinal).Count() != all.Length)
            throw new DomainException("Check-in photos must be distinct.");
        foreach (var photo in additions) photo.AttachTo(Id);
        _shopPhotos.AddRange(additions);
        ContentRevision++;
        ResetModeration();
        Touch();
    }

    public void AddDrinkPhoto(CheckInPhoto photo)
    {
        EnsureNotDeleted();
        ArgumentNullException.ThrowIfNull(photo);
        if (DrinkPhotoId != null || _shopPhotos.Count(p => p.Id != ShelfBagPhotoId) == 0 || photo.OwnerId != UserId
            || photo.CanonicalCheckInId != Guid.Empty && photo.CanonicalCheckInId != Id
            || !string.Equals(photo.ContentType, "image/png", StringComparison.OrdinalIgnoreCase)
            || _shopPhotos.Any(p => p.Id == photo.Id || p.StorageKey == photo.StorageKey))
            throw new DomainException("A drink cutout requires its own PNG and an original photo.");
        photo.AttachTo(Id);
        _shopPhotos.Add(photo);
        DrinkPhotoId = photo.Id;
        ContentRevision++;
        ResetModeration();
        Touch();
    }

    public static CheckIn CreateUnified(Guid userId, Guid shopId, string username, string? text,
        Rating? rating, DateTime visitedAt, CheckInVisibility visibility = CheckInVisibility.Private,
        Guid? id = null)
    {
        ValidateContent(text, rating);
        ValidateVisibility(visibility);
        if (visitedAt == default || visitedAt.Kind != DateTimeKind.Utc
            || visitedAt > DateTime.UtcNow.AddMinutes(BusinessConstants.MaxVisitedAtClockSkewMinutes))
            throw new DomainException("VisitedAt must be a valid UTC visit time and cannot be in the future.");
        if (userId == Guid.Empty) throw new DomainException("UserId is required.");
        if (shopId == Guid.Empty) throw new DomainException("ShopId is required.");
        if (id == Guid.Empty) throw new DomainException("CheckInId is required.");
        var checkIn = new CheckIn(userId, shopId, visitedAt, text, rating, id);
        checkIn.Username = username;
        checkIn.Note = text?.Trim() ?? "";
        checkIn.Rating = rating;
        checkIn.Visibility = visibility;
        checkIn.ResetModeration();
        return checkIn;
    }

    public void UpdateContent(string? text, Rating? rating)
    {
        EnsureNotDeleted();
        if (Kind != CheckInKind.Shop) throw new DomainException("Home check-ins must use the home update operation.");
        ValidateContent(text, rating);
        Note = text?.Trim() ?? "";
        Rating = rating;
        ContentRevision++;
        ResetModeration();
        Touch();
    }

    public void ChangeVisibility(CheckInVisibility visibility)
    {
        EnsureNotDeleted();
        ValidateVisibility(visibility);
        if (Visibility == visibility) return;
        if (visibility == CheckInVisibility.Public) ValidateContent(Note!, Rating);
        Visibility = visibility;
        ContentRevision++;
        ResetModeration();
        Touch();
    }

    public void Delete()
    {
        if (DeletedAtUtc != null) return;
        DeletedAtUtc = DateTime.UtcNow;
        ContentRevision++;
        ResetModeration();
        Touch();
    }

    public bool DeleteByModerator(Guid moderatorId, string? reason)
    {
        reason = reason?.Trim();
        if (moderatorId == Guid.Empty || string.IsNullOrEmpty(reason) || reason.Length > MaxDeletionReasonLength)
            throw new ValidationException($"Deletion reason must contain 1–{MaxDeletionReasonLength} characters and have a moderator.");

        if (DeletedAtUtc != null) return false;

        Delete();
        DeletedByModeratorId = moderatorId;
        DeletionReason = reason;
        return true;
    }

    public bool ApplyModerationDecision(int revision, Guid submissionId, long sequence,
        CheckInModerationState state, string? reason, DateTime decidedAt, bool? leaderboardOverride = null)
    {
        if (DeletedAtUtc != null || Visibility != CheckInVisibility.Public
            || revision != ContentRevision || submissionId == Guid.Empty || sequence <= ModerationDecisionSequence
            || (ModerationSubmissionId != null && ModerationSubmissionId != submissionId)
            || state is not (CheckInModerationState.Pending or CheckInModerationState.Approved or CheckInModerationState.Rejected))
            return false;
        ModerationSubmissionId = submissionId;
        ModerationDecisionSequence = sequence;
        ModerationState = state;
        ApprovedRevision = state == CheckInModerationState.Approved ? ContentRevision : null;
        RejectionReason = state == CheckInModerationState.Rejected ? reason : null;
        LeaderboardOverride = leaderboardOverride;
        if (CountsForLeaderboard) LeaderboardCreditedAtUtc ??= decidedAt;
        if (state == CheckInModerationState.Approved) FirstPublishedAtUtc ??= decidedAt;
        Touch();
        return true;
    }

    public void SetHelpfulCount(int count)
    {
        if (count < 0) throw new DomainException("HelpfulCount cannot be negative.");
        HelpfulCount = count;
        Touch();
    }

    private static void ValidateContent(string? text, Rating? rating)
    {
        if (text?.Trim().Length > BusinessConstants.MaxCheckInNoteLength)
            throw new DomainException($"Text must not exceed {BusinessConstants.MaxCheckInNoteLength} characters.");
        if (rating != null) Rating.Create(rating.Place, rating.Service, rating.Coffee);
    }

    private static void ValidateVisibility(CheckInVisibility visibility)
    {
        if (!Enum.IsDefined(visibility)) throw new DomainException("Visibility must be Private or Public.");
    }

    private void ResetModeration()
    {
        ModerationState = Visibility == CheckInVisibility.Public && DeletedAtUtc == null
            ? CheckInModerationState.Pending : CheckInModerationState.NotSubmitted;
        ApprovedRevision = null;
        ModerationSubmissionId = null;
        ModerationDecisionSequence = 0;
        RejectionReason = null;
        LeaderboardOverride = null;
    }

    private void EnsureNotDeleted()
    {
        if (DeletedAtUtc != null) throw new DomainException("Deleted check-ins cannot be changed.");
    }

    private void Touch()
    {
        RowVersion = Guid.NewGuid();
        UpdatedAtUtc = DateTime.UtcNow;
        LeaderboardVersion = checked(LeaderboardVersion + 1);
    }
}
