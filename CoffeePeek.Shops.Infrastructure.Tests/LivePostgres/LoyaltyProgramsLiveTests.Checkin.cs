using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using CoffeePeek.Shops.Persistance.Loyalty;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task CheckinIsScopedAndCreditedOnceWithoutEnrollmentOrPayment()
    {
        var setup = await Setup();
        var other = await Setup();
        var issue = new LoyaltyCheckinCommand(Guid.NewGuid(), Guid.NewGuid(), setup.Seed.Shop.Id, null);
        async Task<LoyaltyCheckinDto> Run(LoyaltyCheckinCommand cmd)
        {
            await using var db = fixture.Context(false);
            return await Qr(db).CheckinAsync(cmd, Ct);
        }
        var pending = await Run(issue);
        Assert.Equal("pending", pending.Status);
        Assert.Matches("^CPCHK1:[0-9a-f]{64}$", pending.Token!);
        Assert.Equal(pending.Token, (await Run(issue)).Token);
        var read = issue with { ReadOnly = true, CoffeeShopId = Guid.Empty };
        Assert.Null((await Run(read)).Token);
        await Assert.ThrowsAsync<NotFoundException>(() => Run(read with { ActorId = Guid.NewGuid() }));
        var scan = new LoyaltyCheckinCommand(setup.Seed.Owner, Guid.Empty, issue.CoffeeShopId, pending.Token);
        await Assert.ThrowsAsync<ForbiddenException>(() => Run(scan with { ActorId = Guid.NewGuid() }));
        await Assert.ThrowsAsync<NotFoundException>(() => Run(scan with { ActorId = other.Seed.Owner, CoffeeShopId = other.Seed.Shop.Id }));
        clock.Now = pending.ExpiresAt;
        Assert.Equal("expired", (await Run(scan)).Status);
        var fresh = await Run(issue);
        Assert.NotEqual(pending.Token, fresh.Token);
        await Assert.ThrowsAsync<NotFoundException>(() => Run(scan));
        var current = scan with { ScanToken = fresh.Token };
        var results = await Task.WhenAll(Run(current), Run(current));
        Assert.All(results, result => Assert.Equal("credited", result.Status));
        Assert.Equal("credited", (await Run(read)).Status);
        Assert.Null((await Run(issue)).Token);
        await using var check = fixture.Context(false);
        Assert.Single(await check.Set<LoyaltyOperationReceipt>().Where(x => x.RequestId == issue.CheckInAttemptId &&
            x.Operation == "CheckinCreditV1").ToListAsync(Ct));
        Assert.False(await check.Set<LoyaltyOrder>().AnyAsync(x => x.BusinessId == setup.Business.BusinessId, Ct));
        Assert.False(await check.Set<LoyaltyCoupon>().AnyAsync(x => x.BusinessId == setup.Business.BusinessId, Ct));
    }
}
