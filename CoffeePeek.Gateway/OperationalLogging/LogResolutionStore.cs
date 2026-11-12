using System.Text.Json;
using CoffeePeek.Shared.Web.Logging;

namespace CoffeePeek.Gateway.OperationalLogging;

// The gateway is the only writer. Replacing the snapshot atomically also makes a batch
// visible as one update and lets readers keep using the previous snapshot during the write.
public sealed class LogResolutionStore(OperationalLogArchive archive, TimeProvider clock) : IDisposable
{
    private readonly SemaphoreSlim writes = new(1);
    private string PathToSnapshot => Path.Combine(archive.DirectoryPath, "error-resolutions.json");

    public async Task<Dictionary<string, LogResolution>> ReadAsync(CancellationToken ct)
    {
        try
        {
            await using var file = new FileStream(PathToSnapshot, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, bufferSize: 4096, FileOptions.Asynchronous);
            return await JsonSerializer.DeserializeAsync<Dictionary<string, LogResolution>>(file, cancellationToken: ct)
                   ?? throw new JsonException("Invalid operational log resolution snapshot.");
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
    }

    public async Task SetAsync(IReadOnlyList<string> ids, bool resolved, Guid adminId, CancellationToken ct)
    {
        await writes.WaitAsync(ct);
        try
        {
            var snapshot = await ReadAsync(ct);
            var now = clock.GetUtcNow();
            var expired = snapshot.Where(pair => pair.Value.ResolvedAtUtc <= now - OperationalLogArchive.Retention)
                .Select(pair => pair.Key).ToArray();
            var changed = expired.Length != 0;
            foreach (var id in expired)
                snapshot.Remove(id);

            foreach (var id in ids)
                changed |= resolved
                    ? snapshot.TryAdd(id, new LogResolution(now, adminId))
                    : snapshot.Remove(id);

            if (changed)
                await ReplaceSnapshotAsync(snapshot, ct);
        }
        finally
        {
            writes.Release();
        }
    }

    private async Task ReplaceSnapshotAsync(Dictionary<string, LogResolution> snapshot, CancellationToken ct)
    {
        Directory.CreateDirectory(archive.DirectoryPath);
        var temporaryPath = PathToSnapshot + ".tmp";
        try
        {
            await using (var file = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(file, snapshot, cancellationToken: ct);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, PathToSnapshot, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    public void Dispose() => writes.Dispose();
}
