using CoffeePeek.Shared.Kernel.Exceptions;

namespace CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

internal static class LoyaltyValidation
{
    internal static Guid Id(Guid value) => value != Guid.Empty
        ? value : throw new DomainException("A loyalty identifier is required.");
    internal static Guid? OptionalId(Guid? value) => value is null ? null : Id(value.Value);
    internal static string Text(string value, int limit)
    {
        value = value?.Trim() ?? "";
        return value.Length > 0 && value.Length <= limit ? value
            : throw new DomainException("Loyalty text is missing or too long.");
    }
    internal static int Positive(int value) => value > 0 ? value
        : throw new DomainException("A positive loyalty quantity is required.");
    internal static DateTime Utc(DateTime value) => value.Kind == DateTimeKind.Utc ? value
        : throw new DomainException("A UTC loyalty timestamp is required.");
    internal static Guid[] DrinkIds(Guid[] values)
    {
        if (values is null || values.Length == 0 || values.Any(x => x == Guid.Empty))
            throw new DomainException("Loyalty drink identifiers are required.");
        return values.Distinct().Order().ToArray();
    }
    internal static T Defined<T>(T value) where T : struct, Enum => Enum.IsDefined(value) ? value
        : throw new DomainException("Unknown loyalty state.");
}
