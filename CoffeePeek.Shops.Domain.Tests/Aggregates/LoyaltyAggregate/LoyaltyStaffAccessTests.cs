using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
namespace CoffeePeek.Shops.Domain.Tests.Aggregates.LoyaltyAggregate;
public sealed class LoyaltyStaffAccessTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void InvitationValidityIsBounded(int days) => Assert.Throws<DomainException>(() => Invitation(Now.AddDays(days)));
    [Fact]
    public void OnlyBoundRecipientCanAcceptAndOnlyOnce()
    {
        var invite = Invitation(Now.AddDays(1));
        Assert.Throws<DomainException>(() => invite.Accept(Guid.NewGuid(), Guid.NewGuid(), Now));
        invite.Accept(invite.RecipientUserId, Guid.NewGuid(), Now);
        Assert.Equal(Now, invite.AcceptedAtUtc);
        Assert.Empty(invite.ProtectedToken);
        Assert.Throws<ConflictException>(() => invite.Accept(invite.RecipientUserId, Guid.NewGuid(), Now));
    }
    [Fact]
    public void ExpiredOrCancelledInvitationCannotBeAccepted()
    {
        var invite = Invitation(Now.AddDays(1));
        Assert.Throws<ConflictException>(() => invite.Accept(invite.RecipientUserId, Guid.NewGuid(), Now.AddDays(1)));
        invite.Cancel(Now);
        Assert.Empty(invite.ProtectedToken);
        Assert.Throws<ConflictException>(() => invite.Accept(invite.RecipientUserId, Guid.NewGuid(), Now));
    }
    [Fact]
    public void RevocationAdvancesRevisionAndKeepsActorAndRequest()
    {
        var grant = new LoyaltyStaffGrant(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now);
        var actor = Guid.NewGuid(); var request = Guid.NewGuid();
        Assert.Throws<ConflictException>(() => grant.Revoke(actor, request, 1, Now));
        grant.Revoke(actor, request, 0, Now);
        Assert.False(grant.IsActive);
        Assert.Equal(1, grant.Revision);
        Assert.Equal(actor, grant.RevokedByUserId);
        Assert.Equal(request, grant.RevokeRequestId);
    }
    private static LoyaltyStaffInvitation Invitation(DateTime expiry) => new(Guid.NewGuid(), Guid.NewGuid(),
        Guid.NewGuid(), Guid.NewGuid(), new string('A', 64), new string('B', 64), "encrypted", Now, expiry);
}
