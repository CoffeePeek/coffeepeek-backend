using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task ConfirmHandlerBindsExactQuoteAndReplaysOneCommittedOutcome()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var basket = await Basket(db, s, issue, 4);
        var store = Orders(db);
        var quote = await store.QuoteAsync(basket, Ct);
        var pay = new ConfirmLoyaltyOrderCommand(basket.ActorId, Guid.NewGuid(), quote.OrderId, quote.QuoteId, quote.QuoteRevision, true);
        await Assert.ThrowsAsync<ConflictException>(() => LoyaltyOrderHandler.Handle(pay with { QuoteId = Guid.NewGuid() }, store, Ct));
        var receipt = (await LoyaltyOrderHandler.Handle(pay, store, Ct)).Data;
        var replay = (await LoyaltyOrderHandler.Handle(pay, store, Ct)).Data;
        Assert.Equal("Committed", receipt.State);
        Assert.Equal(receipt.LedgerOperationIds, replay.LedgerOperationIds);
        Assert.Single(await db.Set<LoyaltyLedgerEntry>().Where(x => x.OrderId == quote.OrderId).ToArrayAsync(Ct));
        var cancel = new CancelLoyaltyOrderCommand(basket.ActorId, Guid.NewGuid(), quote.OrderId, quote.QuoteRevision);
        Assert.Equal("Committed", (await LoyaltyOrderHandler.Handle(cancel, store, Ct)).Data.State);
    }

    [Fact]
    public async Task OrderCancellationResolvesOnlyTheAuthorizedOriginalRevisionAndNeverAuthorizesPayment()
    {
        var s = await Setup();
        await using var db = fixture.Context(false);
        var issue = await JoinForQr(s, db);
        var basket = await Basket(db, s, issue, 4);
        var store = Orders(db);
        var quote = await store.QuoteAsync(basket, Ct);
        var cancel = new CancelLoyaltyOrderCommand(basket.ActorId, Guid.NewGuid(), quote.OrderId, quote.QuoteRevision);
        await Assert.ThrowsAsync<ValidationException>(() =>
            store.ConfirmAsync(Decision(basket, quote) with { QuoteId = null }, true, Ct));
        await Assert.ThrowsAsync<ConflictException>(() =>
            LoyaltyOrderHandler.Handle(cancel with { QuoteRevision = quote.QuoteRevision + 1 }, store, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            LoyaltyOrderHandler.Handle(cancel with { ActorId = issue.ActorId }, store, Ct));
        Assert.Equal("Reserved", (await Qr(db).OutcomeAsync(new(basket.ActorId, quote.OrderId, true), Ct)).State);
        var first = (await LoyaltyOrderHandler.Handle(cancel, store, Ct)).Data;
        Assert.Equal("Cancelled", first.State);
        Assert.Equal(first.ServerTime, (await LoyaltyOrderHandler.Handle(cancel, store, Ct)).Data.ServerTime);
        Assert.Equal("Cancelled", (await store.CancelAsync(Decision(basket, quote) with { RequestId = cancel.RequestId }, Ct)).State);
        Assert.False(await db.Set<LoyaltyLedgerEntry>().AnyAsync(x => x.OrderId == quote.OrderId, Ct));
    }
}
