using CoffeePeek.Contract.Dtos.CheckIns;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using MapsterMapper;

namespace CoffeePeek.Moderation.Application.Services;

public sealed class CurrentCheckInReviews(
    ICurrentCheckInsClient checkIns, IQueryModerationReviewRepository reviews, IMapper mapper)
{
    public async Task<CurrentCheckInsPage> GetPageAsync(CurrentCheckInsQuery query, CancellationToken ct)
    {
        var page = await checkIns.GetPageAsync(query, ct);
        var revisions = page.Items.Where(checkIn => checkIn.CurrentState != CheckInCurrentState.Deleted)
            .ToDictionary(checkIn => checkIn.CheckInId, checkIn => checkIn.ContentRevision);
        var matching = (await reviews.GetMatchingRevisionsAsync(revisions, ct))
            .ToDictionary(review => review.CheckInId, review => mapper.Map<ModerationReviewDto>(review));

        return page with
        {
            Items = page.Items.Select(checkIn => matching.TryGetValue(checkIn.CheckInId, out var submission)
                ? checkIn with
                {
                    Id = submission.Id,
                    HasCurrentSubmission = true,
                    Photos = submission.Photos,
                    ModerationStatus = submission.ModerationStatus,
                    RejectedReason = submission.RejectedReason,
                    ModeratedBy = submission.ModeratedBy,
                    ModeratedAt = submission.ModeratedAt,
                    LeaderboardOverride = submission.LeaderboardOverride,
                    LeaderboardReason = submission.LeaderboardReason
                }
                : checkIn).ToArray()
        };
    }
}
