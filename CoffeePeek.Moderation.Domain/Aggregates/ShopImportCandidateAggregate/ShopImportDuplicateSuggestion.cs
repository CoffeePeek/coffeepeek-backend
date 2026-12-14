using CoffeePeek.Shared.Domain.Entities;

namespace CoffeePeek.Moderation.Domain.Aggregates.ShopImportCandidateAggregate;

// Archive-only EF mapping. No workflow writes to this table.
public sealed class ShopImportDuplicateSuggestion : Entity<Guid>
{
    public Guid LeftCandidateId { get; private set; }
    public Guid RightCandidateId { get; private set; }
    public int Score { get; private set; }
    public double DistanceMeters { get; private set; }
    public List<string> Reasons { get; private set; } = [];
    public ImportDuplicateStatus Status { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTimeOffset? ReviewedAtUtc { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private ShopImportDuplicateSuggestion()
    {
    }

}
