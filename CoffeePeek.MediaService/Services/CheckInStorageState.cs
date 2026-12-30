using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.MediaService.Services;

/// <summary>A bounded readiness lease, separate from per-reader business authorization.</summary>
public sealed class CheckInStorageState(TimeProvider clock)
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromSeconds(30);
    private long lastSuccess;
    private int verified;
    private StorageAuditFailure? lastFailure;

    public bool IsReady => Volatile.Read(ref verified) == 1
        && clock.GetElapsedTime(Interlocked.Read(ref lastSuccess)) < MaximumAge;

    public StorageAuditFailure? LastFailure => Volatile.Read(ref lastFailure);
    public string SafeFailureDescription => IsReady ? "None" : (LastFailure ?? (Volatile.Read(ref verified) == 1
        ? StorageAuditFailure.LeaseExpired : StorageAuditFailure.Unverified)).SafeDescription;

    public void MarkVerified(long observedAt)
    {
        Interlocked.Exchange(ref lastSuccess, observedAt);
        Volatile.Write(ref lastFailure, null);
        Volatile.Write(ref verified, 1);
    }

    /// <summary>Transient failures leave the current lease to expire by itself; any other failure revokes it now.</summary>
    /// <returns>Whether the lease is still valid.</returns>
    public bool RecordFailure(StorageAuditFailure failure)
    {
        if (failure.IsTransient) Volatile.Write(ref lastFailure, failure);
        else Invalidate(failure);
        return IsReady;
    }

    public void Invalidate(StorageAuditFailure? failure = null)
    {
        Volatile.Write(ref lastFailure, failure ?? StorageAuditFailure.Unverified);
        Volatile.Write(ref verified, 0);
    }

    public void RequireReady()
    {
        if (!IsReady) throw new ServiceUnavailableException("Private photo storage is unavailable.");
    }
}
