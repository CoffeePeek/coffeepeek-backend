using System.ComponentModel.DataAnnotations;
using CoffeePeek.Account.Domain.Entities.UserAggregate;

namespace CoffeePeek.Account.Application.Features.Admin.Users;

public record GetAdminUsersQuery(
    [Range(1, int.MaxValue)] int Page = 1,
    [Range(1, 100)] int PageSize = 20,
    [StringLength(100)] string? Search = null,
    [StringLength(50)] string? Role = null,
    UserActivityFilter? Activity = null,
    [Required, RegularExpression("^(all|week|month)$")] string Period = "all",
    [Required, RegularExpression("^(createdAtUtc|homeCheckIns|shopCheckIns|addedShops|addedRoasters|edits)$")] string SortBy = "createdAtUtc",
    [Required, RegularExpression("^(asc|desc)$")] string SortDirection = "desc",
    DateOnly? Date = null);
