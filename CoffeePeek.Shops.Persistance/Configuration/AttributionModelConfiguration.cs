using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace CoffeePeek.Shops.Persistance.Configuration;
/// <summary>One owning module and one migration boundary for attribution data.</summary>
public static class AttributionModelConfiguration
{
    public static void Configure(ModelBuilder model)
    {
        var publisher = Entity<AcquisitionPublisher>(model, "AcquisitionPublishers");
        publisher.Property(x => x.Source).HasMaxLength(64);
        publisher.Property(x => x.Name).HasMaxLength(120);
        publisher.Property(x => x.ProfileUrl).HasMaxLength(2048);
        publisher.Property(x => x.State).HasMaxLength(16);
        publisher.Property(x => x.Revision).IsConcurrencyToken();
        publisher.HasIndex(x => new { x.Source, x.State });
        var campaign = Entity<AcquisitionCampaign>(model, "AcquisitionCampaigns");
        campaign.Property(x => x.Code).HasMaxLength(64);
        campaign.Property(x => x.Name).HasMaxLength(120);
        campaign.Property(x => x.State).HasMaxLength(16);
        campaign.Property(x => x.Revision).IsConcurrencyToken();
        campaign.HasIndex(x => x.Code).IsUnique();
        var link = Entity<AcquisitionLink>(model, "AcquisitionLinks");
        link.Property(x => x.Code).HasMaxLength(256);
        link.HasIndex(x => x.Code).IsUnique();
        link.Property(x => x.CanonicalPath).HasMaxLength(512);
        link.Property(x => x.Title).HasMaxLength(120);
        link.Property(x => x.Kind).HasMaxLength(16);
        link.Property(x => x.Source).HasMaxLength(64);
        link.Property(x => x.State).HasMaxLength(16);
        Json(link, "DestinationJson", "SourceJson");
        link.Property(x => x.Revision).IsConcurrencyToken();
        link.HasIndex(x => new { x.CreatedAtUtc, x.Id });
        link.HasIndex(x => x.PublisherAccountId);
        link.HasIndex(x => x.CampaignId);
        link.HasOne<AcquisitionPublisher>().WithMany().HasForeignKey(x => x.PublisherAccountId).OnDelete(DeleteBehavior.Restrict);
        link.HasOne<AcquisitionCampaign>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Restrict);
        var share = Entity<AcquisitionShare>(model, "AcquisitionShares");
        share.HasIndex(x => x.LinkId).IsUnique();
        share.HasIndex(x => x.OwnerUserId);
        share.HasOne<AcquisitionLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
        var observer = Entity<AttributionObserver>(model, "AttributionObservers");
        observer.Property(x => x.TokenHash).HasMaxLength(64);
        observer.HasIndex(x => x.TokenHash).IsUnique();
        observer.Property(x => x.SdkDistinctId).HasMaxLength(200);
        observer.Property(x => x.PermissionBasis).HasMaxLength(32);
        observer.Property(x => x.PermissionRevision).HasMaxLength(64);
        Json(observer, "ContextJson");
        observer.HasIndex(x => x.UserId);
        observer.HasIndex(x => x.CreatedAtUtc);
        var click = Entity<AttributionClick>(model, "AttributionClicks");
        click.HasIndex(x => new { x.LinkId, x.ObservedAtUtc });
        click.HasIndex(x => x.ObservedAtUtc);
        click.HasOne<AcquisitionLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Restrict);
        click.HasOne<AttributionObserver>().WithMany().HasForeignKey(x => x.ObserverId).OnDelete(DeleteBehavior.Restrict);
        var touch = Entity<AttributionTouch>(model, "AttributionTouches");
        touch.HasIndex(x => new { x.ObserverId, x.ObservationId }).IsUnique();
        touch.HasIndex(x => x.ReceiptHash).IsUnique();
        touch.Property(x => x.ReceiptHash).HasMaxLength(64);
        touch.Property(x => x.Method).HasMaxLength(32);
        Json(touch, "SourceJson");
        touch.HasIndex(x => new { x.UserId, x.ObservedAtUtc });
        touch.HasIndex(x => new { x.LinkId, x.ObservedAtUtc });
        touch.HasIndex(x => x.ReceivedAtUtc);
        touch.HasIndex(x => x.ReceiptExpiresAtUtc);
        touch.HasOne<AttributionObserver>().WithMany().HasForeignKey(x => x.ObserverId).OnDelete(DeleteBehavior.Restrict);
        touch.HasOne<AcquisitionLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Restrict);
        touch.HasOne<AcquisitionShare>().WithMany().HasForeignKey(x => x.ShareId).OnDelete(DeleteBehavior.SetNull);
        touch.HasOne<AttributionClick>().WithMany().HasForeignKey(x => x.ClickId).OnDelete(DeleteBehavior.SetNull);
        var installation = Entity<AttributionInstallation>(model, "AttributionInstallations");
        installation.HasIndex(x => x.InstallationId).IsUnique();
        installation.HasIndex(x => x.ObservedAtUtc);
        installation.Property(x => x.Platform).HasMaxLength(16);
        installation.Property(x => x.InstallChannel).HasMaxLength(16);
        installation.HasOne<AttributionObserver>().WithMany().HasForeignKey(x => x.ObserverId).OnDelete(DeleteBehavior.Restrict);
        installation.HasOne<AttributionTouch>().WithMany().HasForeignKey(x => x.TouchId).OnDelete(DeleteBehavior.SetNull);
        var account = model.Entity<AccountAttribution>();
        account.ToTable("AccountAttributions");
        account.HasKey(x => x.UserId);
        account.Property(x => x.Revision).IsConcurrencyToken();
        account.Property(x => x.FirstKnownSnapshotJson).HasColumnType("jsonb");
        account.HasOne<AttributionTouch>().WithMany().HasForeignKey(x => x.FirstKnownTouchId).OnDelete(DeleteBehavior.SetNull);
        account.HasOne<AttributionTouch>().WithMany().HasForeignKey(x => x.LastNonDirectTouchId).OnDelete(DeleteBehavior.SetNull);
        var conversion = Entity<AttributionConversionSnapshot>(model, "AttributionConversionSnapshots");
        conversion.HasIndex(x => new { x.ConversionKind, x.BusinessFactKeyHash }).IsUnique();
        conversion.HasIndex(x => new { x.UserId, x.OccurredAtUtc });
        conversion.Property(x => x.BusinessFactKeyHash).HasMaxLength(64);
        conversion.Property(x => x.ConversionKind).HasMaxLength(32);
        Json(conversion, "SnapshotJson");
        var outbox = Entity<AttributionOutboxEvent>(model, "AttributionOutbox");
        outbox.Property(x => x.DeduplicationKey).HasMaxLength(200);
        outbox.HasIndex(x => x.DeduplicationKey).IsUnique();
        outbox.Property(x => x.Event).HasMaxLength(64);
        outbox.Property(x => x.State).HasMaxLength(16);
        outbox.Property(x => x.PermissionBasis).HasMaxLength(32);
        outbox.Property(x => x.PermissionRevision).HasMaxLength(64);
        outbox.Property(x => x.LastOutcomeCode).HasMaxLength(64);
        outbox.HasIndex(x => new { x.RequestId, x.State, x.NextAttemptAtUtc });
        outbox.HasIndex(x => new { x.State, x.LeaseUntilUtc, x.CreatedAtUtc });
        outbox.HasIndex(x => x.CreatedAtUtc);
        outbox.HasIndex(x => x.CompletedAtUtc);
        Json(outbox, "PayloadJson");
        outbox.HasIndex(x => new { x.State, x.NextAttemptAtUtc });
        outbox.HasIndex(x => x.ObserverId);
        outbox.HasIndex(x => x.UserId);
        var idempotency = Entity<AttributionIdempotencyRecord>(model, "AttributionIdempotency");
        idempotency.Property(x => x.ScopeHash).HasMaxLength(64);
        idempotency.Property(x => x.RequestHash).HasMaxLength(64);
        idempotency.HasIndex(x => new { x.ScopeHash, x.RequestKey }).IsUnique();
        idempotency.HasIndex(x => x.ExpiresAtUtc);
        var audit = Entity<AttributionAuditEntry>(model, "AttributionAudit");
        audit.Property(x => x.Action).HasMaxLength(64);
        audit.HasIndex(x => new { x.ResourceId, x.CreatedAtUtc });
    }
    private static EntityTypeBuilder<T> Entity<T>(ModelBuilder model, string table) where T : class
    {
        var b = model.Entity<T>();
        b.ToTable(table);
        b.HasKey("Id");
        b.Property<Guid>("Id").ValueGeneratedNever();
        return b;
    }
    private static void Json<T>(EntityTypeBuilder<T> builder, params string[] names) where T : class
    {
        foreach (var name in names)
            builder.Property<string>(name).HasColumnType("jsonb");
    }
}
