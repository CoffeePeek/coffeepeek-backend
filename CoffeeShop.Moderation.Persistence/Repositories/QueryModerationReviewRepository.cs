using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate;
using CoffeePeek.Moderation.Domain.Common.Enums;
using CoffeeShop.Moderation.Persistence.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Moderation.Persistence.Repositories;

public class QueryModerationReviewRepository(ModerationDbContext dbContext) : IQueryModerationReviewRepository
{
    private readonly DbSet<ModerationReview> _reviewRepository = dbContext.ModerationReviews;

    public Task<ModerationReview?> GetById(Guid id, CancellationToken ct = default)
    {
        return _reviewRepository.AsNoTracking()
            .Include(r => r.ReviewPhotos)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
    }

    public async Task<ModerationReview[]> GetMatchingRevisionsAsync(IReadOnlyDictionary<Guid, int> revisions, CancellationToken ct)
    {
        if (revisions.Count == 0) return [];
        var ids = revisions.Keys.ToArray();
        var allowedRevisions = revisions.Values.Distinct().ToArray();
        var reviews = await _reviewRepository.AsNoTracking()
            .Where(r => ids.Contains(r.CheckInId) && allowedRevisions.Contains(r.ContentRevision))
            .Include(r => r.ReviewPhotos)
            .ToArrayAsync(ct);
        return reviews.Where(r => revisions[r.CheckInId] == r.ContentRevision).ToArray();
    }

    public async Task<(ModerationReview[] Items, int TotalCount)> GetPagedAsync(
        int page,
        int pageSize,
        ModerationStatus? status,
        string? search,
        Guid? userId = null,
        CancellationToken ct = default)
    {
        var query = _reviewRepository.AsNoTracking().Include(r => r.ReviewPhotos).AsQueryable();

        if (status.HasValue)
            query = query.Where(r => r.ModerationStatus == status.Value);

        if (userId.HasValue)
            query = query.Where(r => r.UserId == userId.Value);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = ImportCandidateTextSearch.ToILikeContainsPattern(search);
            query = query.Where(r =>
                EF.Functions.ILike(r.Comment, term, "\\") ||
                EF.Functions.ILike(r.UserName, term, "\\"));
        }

        var totalCount = await query.CountAsync(ct);
        var offset = ((long)page - 1) * pageSize;
        if (offset >= totalCount) return ([], totalCount);
        var items = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenBy(r => r.Id)
            .Skip((int)Math.Max(0, offset))
            .Take(pageSize)
            .ToArrayAsync(ct);

        return (items, totalCount);
    }
}
