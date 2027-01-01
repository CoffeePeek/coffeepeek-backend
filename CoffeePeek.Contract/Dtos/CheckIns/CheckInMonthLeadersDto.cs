namespace CoffeePeek.Contract.Dtos.CheckIns;

/// <summary>Distinct UTC days with accepted check-ins this month, and the people who have more of them.</summary>
public sealed record CheckInMonthLeadersDto(int Days, Guid[] AheadUserIds);
