using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.MediaService.Data;

internal static class CoffeeCutoutConfiguration
{
    public static void Configure(ModelBuilder model)
    {
        var job = model.Entity<CoffeeCutoutJob>();
        job.HasKey(x => x.Id);
        job.HasIndex(x => new { x.PhotoId, x.RecipeVersion }).IsUnique();
        job.HasIndex(x => new { x.Status, x.NextAttemptAtUtc, x.Priority });
        job.HasOne<PhotoMetadata>().WithMany().HasForeignKey(x => x.PhotoId).OnDelete(DeleteBehavior.Restrict);
        job.Property(x => x.SourceKey).HasMaxLength(255);
        job.Property(x => x.StorageKey).HasMaxLength(255);
        job.Property(x => x.Status).HasMaxLength(20);
        job.Property(x => x.FailureCode).HasMaxLength(80);
        var run = model.Entity<CoffeeCutoutBackfillRun>();
        run.HasKey(x => x.Id);
        var item = model.Entity<CoffeeCutoutBackfillItem>();
        item.HasKey(x => new { x.RunId, x.PhotoId });
        item.Property(x => x.ProductIds).HasColumnType("uuid[]");
        item.HasOne<CoffeeCutoutBackfillRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        item.HasOne<CoffeeCutoutJob>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
    }
}
