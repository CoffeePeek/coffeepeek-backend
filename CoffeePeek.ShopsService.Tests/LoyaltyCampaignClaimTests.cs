using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;

namespace CoffeePeek.ShopsService.Tests;

public sealed class LoyaltyCampaignClaimTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(LoyaltyCampaignKind.Gift)]
    [InlineData(LoyaltyCampaignKind.Percent)]
    public void GrantCopiesPublishedBenefitWithAbsoluteExpiryAndNoOrder(LoyaltyCampaignKind kind)
    {
        var ids = new[] { Guid.NewGuid() };
        var offer = new LoyaltyCampaign(Guid.NewGuid(), Guid.NewGuid(), "Drink", kind,
            kind == LoyaltyCampaignKind.Gift ? null : 12.5m, ids, 1, Now.AddDays(1), Now);
        var member = new LoyaltyMembership(offer.BusinessId, offer.ProgramId, Guid.NewGuid(), Guid.NewGuid(), 6, Now);
        Assert.Throws<ConflictException>(() => offer.CreateClaim(member, Now));
        offer.Publish(0, Now);
        var claim = offer.CreateClaim(member, offer.ExpiresAtUtc.AddSeconds(-1));
        Assert.Equal(offer.Id, claim.CampaignId);
        Assert.Equal(offer.DiscountPercent, claim.DiscountPercent);
        Assert.Equal(offer.ExpiresAtUtc, claim.ExpiresAtUtc);
        Assert.Equal(member.UserId, claim.UserId);
        Assert.Null(claim.SourceCycle);
        Assert.Null(claim.SourceOrderId);
        var drink = ids[0];
        ids[0] = Guid.NewGuid();
        claim.DrinkIds[0] = Guid.NewGuid();
        Assert.Equal(drink, Assert.Single(claim.DrinkIds));
        Assert.Throws<ConflictException>(() => offer.CreateClaim(member, offer.ExpiresAtUtc));
        offer.StopIssuance(offer.Revision);
        Assert.Throws<ConflictException>(() => offer.CreateClaim(member, Now));
        Assert.Equal(LoyaltyCouponStatus.Available, claim.Status);
    }

    [Fact]
    public void MembershipMustMatchBothCampaignProgramAndBusiness()
    {
        var offer = new LoyaltyCampaign(Guid.NewGuid(), Guid.NewGuid(), "Drink", LoyaltyCampaignKind.Gift,
            null, [Guid.NewGuid()], 1, Now.AddDays(1), Now);
        offer.Publish(0, Now);
        foreach (var (business, program) in new[] { (offer.BusinessId, Guid.NewGuid()), (Guid.NewGuid(), offer.ProgramId) })
        {
            var member = new LoyaltyMembership(business, program, Guid.NewGuid(), Guid.NewGuid(), 6, Now);
            Assert.Throws<NotFoundException>(() => offer.CreateClaim(member, Now));
        }
    }
}
