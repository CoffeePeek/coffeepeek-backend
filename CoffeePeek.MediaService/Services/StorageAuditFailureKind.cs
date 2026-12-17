namespace CoffeePeek.MediaService.Services;

public enum StorageAuditFailureKind
{
    Unverified,
    PolicyUnverified,
    LeaseExpired,
    Timeout,
    Cancelled,
    Network,
    Tls,
    Http,
    Storage,
    Protocol,
    Unknown
}
