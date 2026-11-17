using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Shops.Application.Features.CheckIn;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;
using DomainCheckIn = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckIn;
using ModerationState = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckInModerationState;
using Visibility = CoffeePeek.Shops.Domain.Aggregates.CheckInAggregate.CheckInVisibility;

namespace CoffeePeek.Shops.Persistance.Queries;

public sealed class CurrentCheckInsReader(ShopsDbContext db) : ICurrentCheckInsReader
{
    public async Task<CurrentCheckInsPage> GetPageAsync(CurrentCheckInsQuery query, CancellationToken ct)
    {
        // Private drafts and private revisions are outside the moderation queue.
        var checkIns = db.CheckIns.AsNoTracking().Where(c => c.Visibility == Visibility.Public);
        checkIns = query.CurrentState switch
        {
            CheckInCurrentState.Pending => checkIns.Where(c => c.DeletedAtUtc == null && c.ModerationState == ModerationState.Pending),
            CheckInCurrentState.Published => checkIns.Where(c => c.DeletedAtUtc == null
                && c.ModerationState == ModerationState.Approved && c.ApprovedRevision == c.ContentRevision),
            CheckInCurrentState.Rejected => checkIns.Where(c => c.DeletedAtUtc == null && c.ModerationState == ModerationState.Rejected),
            CheckInCurrentState.Deleted => checkIns.Where(c => c.DeletedAtUtc != null),
            _ => checkIns
        };
        if (query.UserId is { } userId)
            checkIns = checkIns.Where(c => c.UserId == userId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = "%" + query.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            checkIns = checkIns.Where(c => EF.Functions.ILike(c.Note, term, "\\") || EF.Functions.ILike(c.Username, term, "\\"));
        }

        var count = await checkIns.CountAsync(ct);
        var offset = (query.Page - 1L) * query.PageSize;
        var items = offset >= count ? [] : await checkIns
            .OrderByDescending(c => c.DeletedAtUtc ?? c.CreatedAtUtc).ThenBy(c => c.Id)
            .Skip((int)offset).Take(query.PageSize).ToArrayAsync(ct);

        return new CurrentCheckInsPage(items.Select(Map).ToArray(), count,
            (int)Math.Ceiling(count / (double)query.PageSize), query.Page, query.PageSize);
    }

    private static ModerationReviewDto Map(DomainCheckIn checkIn)
    {
        var content = CheckInMapping.ToDto(checkIn);
        var state = checkIn.DeletedAtUtc.HasValue ? CheckInCurrentState.Deleted
            : checkIn.IsPubliclyVisible ? CheckInCurrentState.Published
            : checkIn.ModerationState == ModerationState.Rejected ? CheckInCurrentState.Rejected
            : CheckInCurrentState.Pending;
        return new ModerationReviewDto
        {
            CheckInId = checkIn.Id,
            ContentRevision = checkIn.ContentRevision,
            CurrentState = state,
            HasCurrentSubmission = false,
            DeletedAtUtc = checkIn.DeletedAtUtc,
            DeletedByModeratorId = checkIn.DeletedByModeratorId,
            DeletionReason = checkIn.DeletionReason,
            UserId = checkIn.UserId,
            UserName = checkIn.Username,
            Kind = content.Kind,
            Home = content.Home,
            ShopId = checkIn.ShopId,
            Text = checkIn.Note,
            Rating = content.Rating,
            CreatedAt = checkIn.CreatedAtUtc,
            VisitedAtUtc = checkIn.VisitedAt,
            DrinkSlug = checkIn.DrinkSlug,
            CustomDrinkName = checkIn.CustomDrinkName,
            DrinkNameRu = checkIn.DrinkNameRu,
            DrinkNameEn = checkIn.DrinkNameEn,
            RejectedReason = checkIn.RejectionReason,
            ModerationStatus = state switch
            {
                CheckInCurrentState.Published => ModerationStatus.Approved,
                CheckInCurrentState.Rejected => ModerationStatus.Rejected,
                _ => ModerationStatus.Pending
            },
            LeaderboardGeoStatus = checkIn.LeaderboardGeoStatus,
            ShopDistanceMeters = checkIn.ShopDistanceMeters,
            LocationAccuracyMeters = checkIn.LocationAccuracyMeters,
            LocationCapturedAtUtc = checkIn.LocationCapturedAtUtc,
            LeaderboardOverride = checkIn.LeaderboardOverride
        };
    }
}
