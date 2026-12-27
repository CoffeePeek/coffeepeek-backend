using CoffeePeek.MediaService.Data;

namespace CoffeePeek.MediaService.Services;

internal static class CleanupBatch
{
    /// <summary>One broken object must not stop the rest. It keeps its row, so the next pass tries it again.</summary>
    internal static async Task RunAsync<T>(IEnumerable<T> items, Func<T, Guid> id, Func<T, Task> clean,
        MediaDbContext db, ILogger logger, CancellationToken ct)
    {
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try { await clean(item); }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // Unsaved changes of the failed item must not be saved with the next one.
                db.ChangeTracker.Clear();
                logger.LogWarning(ex, "Cleanup of {Item} failed and will be retried on the next pass.", id(item));
            }
        }
    }
}
