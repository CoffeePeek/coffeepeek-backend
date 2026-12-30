namespace CoffeePeek.DeletedAccountCleanup;

/// <summary>A safety check failed; nothing more is published.</summary>
public sealed class CleanupRefusedException(string message) : Exception(message);
