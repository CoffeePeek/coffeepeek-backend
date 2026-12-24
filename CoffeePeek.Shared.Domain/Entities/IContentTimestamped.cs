namespace CoffeePeek.Shared.Domain.Entities;

/// <summary>
/// The aggregate sets <see cref="IAuditableEntity.UpdatedAtUtc"/> itself when its user-visible content changes.
/// Persistence must not advance it for technical saves.
/// </summary>
public interface IContentTimestamped : IAuditableEntity;
