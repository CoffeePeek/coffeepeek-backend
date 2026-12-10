using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Data;

public class MediaDbContext(DbContextOptions<MediaDbContext> options) : DbContext(options)
{
    public DbSet<PhotoMetadata> Photos => Set<PhotoMetadata>();
    public DbSet<OwnershipEvidenceBinding> OwnershipEvidenceBindings => Set<OwnershipEvidenceBinding>();
    public DbSet<PhotoVariantJob> PhotoVariantJobs => Set<PhotoVariantJob>();
    public DbSet<PhotoVariant> PhotoVariants => Set<PhotoVariant>();
    public DbSet<PhotoVariantArtifact> PhotoVariantArtifacts => Set<PhotoVariantArtifact>();
    public DbSet<CheckInPhotoTombstone> CheckInPhotoTombstones => Set<CheckInPhotoTombstone>();
    public DbSet<PhotoBackfillRun> PhotoBackfillRuns => Set<PhotoBackfillRun>();
    public DbSet<CoffeeCutoutJob> CoffeeCutoutJobs => Set<CoffeeCutoutJob>();
    public DbSet<CoffeeCutoutBackfillRun> CoffeeCutoutBackfillRuns => Set<CoffeeCutoutBackfillRun>();
    public DbSet<CoffeeCutoutBackfillItem> CoffeeCutoutBackfillItems => Set<CoffeeCutoutBackfillItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OwnershipEvidenceBinding>(entity =>
        {
            entity.HasKey(x => new { x.PhotoId, x.ClaimId });
            entity.HasOne<PhotoMetadata>().WithMany().HasForeignKey(x => x.PhotoId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<PhotoMetadata>(entity =>
        {
            entity.ToTable("Photos", table => table.HasCheckConstraint(
                "CK_Photos_ShopAttachmentPair",
                "(\"ShopAttachmentId\" IS NULL) = (\"ShopAttachmentKind\" IS NULL)"));
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Id).ValueGeneratedOnAdd();

            entity.Property(p => p.StorageKey).IsRequired().HasMaxLength(255);
            entity.HasIndex(p => p.StorageKey).IsUnique();

            entity.Property(p => p.FileName).IsRequired().HasMaxLength(255);
            entity.Property(p => p.ContentType).IsRequired().HasMaxLength(100);
            entity.Property(p => p.SizeBytes).IsRequired();
            entity.Property(p => p.BucketType).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.Status).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.OwnerType).IsRequired().HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.OwnerId).IsRequired();
            entity.Property(p => p.CheckInId);
            entity.Property(p => p.OwnershipClaimId);
            entity.HasIndex(p => p.OwnershipClaimId);
            entity.Property(p => p.ShelfBagId);
            entity.Property(p => p.CollectionId);
            entity.Property(p => p.EditorialUploadedById);
            entity.Property(p => p.EditorialCropJson).HasMaxLength(255);
            entity.Property(p => p.EditorialSourceContentType).HasMaxLength(100);
            entity.Property(p => p.ShopAttachmentId);
            entity.Property(p => p.ShopAttachmentKind).HasConversion<string>().HasMaxLength(20);
            entity.Property(p => p.ClaimedAtUtc);
            entity.Property(p => p.OriginalStorageKey).HasMaxLength(255);
            entity.Property(p => p.UploadedAt).IsRequired();
            entity.Property(p => p.DeletedAt);

            entity.HasIndex(p => new { p.OwnerType, p.OwnerId });
            entity.HasIndex(p => p.Status);
            entity.HasIndex(p => p.CheckInId);
            entity.HasIndex(p => p.ShelfBagId);
            entity.HasIndex(p => p.CollectionId);
            entity.HasIndex(p => new { p.ShopAttachmentId, p.ShopAttachmentKind });
        });

        modelBuilder.ApplyConfiguration(new PhotoVariantJobConfiguration());
        modelBuilder.ApplyConfiguration(new PhotoVariantConfiguration());
        modelBuilder.ApplyConfiguration(new PhotoBackfillRunConfiguration());
        modelBuilder.Entity<CheckInPhotoTombstone>().HasKey(x => x.CheckInId);
        modelBuilder.Entity<CheckInPhotoTombstone>().Property(x => x.CheckInId).ValueGeneratedNever();
        modelBuilder.Entity<PhotoVariantArtifact>(entity =>
        {
            entity.HasKey(x => x.ObjectKey);
            entity.Property(x => x.ObjectKey).HasMaxLength(255);
            entity.HasIndex(x => x.CreatedAtUtc);
            entity.HasOne<PhotoVariantJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });
        base.OnModelCreating(modelBuilder);
        CoffeeCutoutConfiguration.Configure(modelBuilder);
    }
}
