using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Domain.Tests.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyProgramLifecycleTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    [Fact]
    public void PublicationPauseAndResumeRespectRevisionAndKeepPublishedRule()
    {
        var program = new LoyaltyProgram(Guid.NewGuid(), "Program", Now);
        var rule = Rule(program, 1, 6);
        program.Publish(rule, "Published", 0);
        program.SetPaused(true, 1);
        Assert.Equal(LoyaltyProgramStatus.Paused, program.Status);
        Assert.Equal(rule.Id, program.CurrentRuleVersionId);
        Assert.Throws<ConflictException>(() => program.SetPaused(false, 1));
        program.SetPaused(false, 2);
        Assert.Equal(LoyaltyProgramStatus.Active, program.Status);
        Assert.Equal(3, program.Revision);
    }
    [Fact]
    public void PublishingNextVersionDoesNotRewriteMembershipOrOldRules()
    {
        var program = new LoyaltyProgram(Guid.NewGuid(), "Program", Now);
        var first = Rule(program, 1, 6); program.Publish(first, "Program", 0);
        var member = new LoyaltyMembership(program.BusinessId, program.Id, Guid.NewGuid(), first.Id, first.Threshold, Now);
        program.Publish(Rule(program, 2, 8), "New", 1);
        Assert.Equal(first.Id, member.RuleVersionId);
        Assert.Equal(6, member.Threshold);
        Assert.Equal(6, first.Threshold);
    }
    [Fact]
    public void DraftHasDefensiveSetsAndCannotChangeItsProgramIdentity()
    {
        var ids = new[] { Guid.NewGuid() }; var business = Guid.NewGuid(); var program = Guid.NewGuid();
        var draft = new LoyaltyProgramDraft(business, program, "Draft", 6, ids, ids, ids, false, 90);
        var original = draft.PointIds.Single(); ids[0] = Guid.NewGuid(); draft.PointIds[0] = Guid.NewGuid();
        Assert.Equal(original, draft.PointIds.Single());
        Assert.Throws<DomainException>(() => draft.Replace(new(business, Guid.NewGuid(), "Wrong", 6, ids, ids, ids, false, 90)));
    }
    [Fact]
    public void PublishedCampaignCannotBeEditedAndStopDoesNotExtendCouponValidity()
    {
        var business = Guid.NewGuid(); var campaign = new LoyaltyCampaign(business, Guid.NewGuid(), "Offer", LoyaltyCampaignKind.Percent, 20, [Guid.NewGuid()], 10, Now.AddDays(1), Now);
        var coupon = new LoyaltyCoupon(business, Guid.NewGuid(), Guid.NewGuid(), campaign.Id, null, null, campaign.DrinkIds, 20, campaign.ExpiresAtUtc, Now);
        campaign.Publish(0, Now); campaign.StopIssuance(1);
        Assert.Throws<ConflictException>(() => campaign.Edit("Changed", LoyaltyCampaignKind.Gift, null, campaign.DrinkIds, 10, Now.AddDays(5), 2, Now));
        Assert.Equal(Now.AddDays(1), coupon.ExpiresAtUtc);
        Assert.Equal(LoyaltyCouponStatus.Available, coupon.Status);
    }
    [Fact]
    public void ExpiredDraftCannotBePublished()
    {
        var campaign = new LoyaltyCampaign(Guid.NewGuid(), Guid.NewGuid(), "Expired", LoyaltyCampaignKind.Gift, null, [Guid.NewGuid()], 1, Now.AddDays(1), Now);
        Assert.Throws<ConflictException>(() => campaign.Publish(0, Now.AddDays(1)));
    }
    private static LoyaltyRuleVersion Rule(LoyaltyProgram p, int number, int threshold) =>
        new(p.BusinessId, p.Id, number, threshold, [Guid.NewGuid()], [Guid.NewGuid()], false, 90, Now);
}
