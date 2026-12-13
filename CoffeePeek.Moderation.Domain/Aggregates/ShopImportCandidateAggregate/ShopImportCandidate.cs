using CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;
using CoffeePeek.Shared.Domain.Entities;

namespace CoffeePeek.Moderation.Domain.Aggregates.ShopImportCandidateAggregate;

// Archive-only EF mapping. No workflow writes to this table.
public sealed class ShopImportCandidate : Entity<Guid>
{
    public const int MaxNameLength = 200;
    public const int MaxAddressLength = 500;
    public const int MaxPhoneLength = 200;
    public const int MaxWebsiteLength = 2048;
    public const int MaxInstagramLength = 255;
    public const int MaxOpeningHoursLength = 2000;
    public const int MaxCuisineLength = 200;
    public const int MaxBrandLength = 200;
    public const int MaxCheckDateLength = 32;
    public const int MaxGoogleMapsUriLength = 2048;

    public ImportSource Source { get; private set; }
    public string ExternalId { get; private set; } = null!;
    public string? Name { get; private set; }
    public string? Address { get; private set; }
    public decimal Latitude { get; private set; }
    public decimal Longitude { get; private set; }
    public string? Phone { get; private set; }
    public string? Website { get; private set; }
    public string? Instagram { get; private set; }
    public string? OpeningHours { get; private set; }
    public string? Cuisine { get; private set; }
    public string? Brand { get; private set; }
    public DateTimeOffset? OsmUpdatedAt { get; private set; }
    public int? OsmAgeDays { get; private set; }
    public string? CheckDate { get; private set; }
    public List<string> Signals { get; private set; } = [];
    public ImportCollectorBucket CollectorBucket { get; private set; }
    public ImportQueueStatus QueueStatus { get; private set; }
    public ImportCoffeeFocus? CoffeeFocus { get; private set; }
    public List<string> TagSlugs { get; private set; } = [];
    public ImportGoogleBusinessStatus? GoogleBusinessStatus { get; private set; }
    public string? GoogleMapsUri { get; private set; }
    public DateTimeOffset? GoogleFetchedAtUtc { get; private set; }
    public Guid? ReviewedByUserId { get; private set; }
    public DateTimeOffset? ReviewedAtUtc { get; private set; }
    public Guid? ResultingShopId { get; private set; }
    public ImportRejectReason? RejectReason { get; private set; }
    public MenuDraft? Menu { get; private set; }

    // ReSharper disable once UnusedMember.Local
    private ShopImportCandidate()
    {
    }

}
