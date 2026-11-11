namespace CoffeePeek.Account.Domain.Entities.UserAggregate;

public record AdminUserListItem(User User, DateTime? LastActiveAtUtc);
