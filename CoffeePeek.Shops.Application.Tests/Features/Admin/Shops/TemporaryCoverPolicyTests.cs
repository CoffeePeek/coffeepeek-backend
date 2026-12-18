using System;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.TemporaryCovers;

namespace CoffeePeek.Shops.Application.Tests.Features.Admin.Shops;

public class TemporaryCoverPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Shop = new("11111111-1111-1111-1111-111111111111");
    private static readonly CoverGrant Grant = new(Shop, "pilot", new string('a',64), new("22222222-2222-2222-2222-222222222222"),
        "rights:1","https://example.test/asset","Studio",Now.AddDays(1));
    private static readonly VerifiedCoverRights Rights = new("rights:1",Shop,Grant.Sha256,Grant.SourceUrl,"Studio",Now.AddDays(2),true,true);
    private static CoverReviewOutcome Review(TemporaryCoverReceipt? previous = null, TemporaryCoverReceipt? current = null,
        long revision = 2, PermanentCoverEvidence permanent = PermanentCoverEvidence.Absent, CoverGrant? proposed = null) =>
        TemporaryCoverPolicy.Review(Shop,proposed ?? Grant,Rights,2,revision,permanent,previous,current,Now);

    [Fact]
    public void Recheck_fences_changed_inventory_and_preserves_permanent()
    {
        Assert.Equal(CoverReviewOutcome.Attach,Review());
        Assert.Equal(CoverReviewOutcome.StaleInventory,Review(revision:3));
        Assert.Equal(CoverReviewOutcome.KeepPermanent,Review(revision:3,permanent:PermanentCoverEvidence.Present));
        Assert.Equal(CoverReviewOutcome.Reject,Review(permanent:PermanentCoverEvidence.Unknown));
    }

    [Fact]
    public void Replay_is_exact_and_never_resurrects_or_replaces()
    {
        var attached = new TemporaryCoverReceipt(Grant);
        Assert.Equal(CoverReviewOutcome.AlreadyApplied,Review(attached,attached,revision:3));
        Assert.Equal(CoverReviewOutcome.Conflict,Review(attached,attached,proposed:Grant with { ExpiresAt = Grant.ExpiresAt.AddMinutes(1) }));
        var ended = attached.EndOnce(CoverEnd.Withdrawn);
        Assert.Same(ended,ended.EndOnce(CoverEnd.Superseded));
        Assert.Equal(CoverReviewOutcome.Suppressed,Review(ended));
        Assert.Equal(CoverReviewOutcome.Suppressed,Review(attached));
        Assert.Equal(CoverReviewOutcome.Conflict,Review(current:attached,proposed:Grant with { BatchId = "other" }));
    }

    [Fact]
    public void Delivery_checks_precedence_expiry_scope_and_withdrawal_each_time()
    {
        var attached = new TemporaryCoverReceipt(Grant);
        CoverReadChoice Select(VerifiedCoverRights? rights, DateTimeOffset when, TemporaryCoverReceipt? receipt = null,
            PermanentCoverEvidence p = PermanentCoverEvidence.Absent) => TemporaryCoverPolicy.Select(Shop,p,receipt ?? attached,rights,when);
        Assert.Equal(CoverReadChoice.Temporary,Select(Rights,Grant.ExpiresAt.AddTicks(-1)));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights,Grant.ExpiresAt));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights,Now,attached.EndOnce(CoverEnd.Withdrawn)));
        Assert.Equal(CoverReadChoice.Permanent,Select(Rights,Now,p:PermanentCoverEvidence.Present));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights,Now,p:PermanentCoverEvidence.Unknown));
        Assert.Equal(CoverReadChoice.Fallback,Select(null,Now));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights with { AppAllowed = false },Now));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights with { RequiredCredit = "other" },Now));
        Assert.Equal(CoverReadChoice.Fallback,Select(Rights with { ValidUntil = Now },Now));
        Assert.Equal(CoverReadChoice.Fallback,TemporaryCoverPolicy.Select(Guid.NewGuid(),PermanentCoverEvidence.Absent,attached,Rights,Now));
    }
}
