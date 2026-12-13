using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Contract.Dtos.Admin;
using CoffeePeek.Shared.Kernel.Response;

namespace CoffeePeek.Moderation.Application.Features.Admin.Stats;

public static class GetAdminModerationStatsHandler
{
    public static async Task<Response<AdminServiceStatsDto>> Handle(
        GetAdminModerationStatsQuery _,
        IAdminModerationStatsQueryRepository repository,
        CancellationToken ct)
    {
        var (pendingShops, pendingCheckIns) = await repository.GetStatsAsync(ct);

        return Response<AdminServiceStatsDto>.Success(new AdminServiceStatsDto(
            PendingModerationShops: pendingShops,
            PendingModerationCheckIns: pendingCheckIns));
    }
}
