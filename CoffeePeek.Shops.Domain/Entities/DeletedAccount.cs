namespace CoffeePeek.Shops.Domain.Entities;

/// <summary>Permanent mark that an account was deleted, so an already accepted request cannot write its data again.</summary>
public sealed class DeletedAccount
{
    public Guid UserId { get; private set; }
    public DateTime DeletedAtUtc { get; private set; }

    private DeletedAccount() { }

    public DeletedAccount(Guid userId, DateTime deletedAtUtc)
    {
        UserId = userId;
        DeletedAtUtc = deletedAtUtc;
    }
}
