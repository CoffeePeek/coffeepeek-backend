namespace CoffeePeek.Contract.Dtos.CheckIns;

public sealed record CheckInStreakDto(int Days, bool CheckedInToday, string LocalDate, long DeadlineUnixSeconds);
