using CoffeePeek.Shared.Kernel.Response;
using Wolverine.Attributes;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

// The store owns one explicit transaction spanning access, locks, decision and receipt.
[NonTransactional]
public static class LoyaltyOrderHandler
{
    public static async Task<Response<LoyaltyWorkQuoteDto>> Handle(LoyaltyQuoteInput input, ILoyaltyOrderStore store,
        CancellationToken ct) =>
        Response<LoyaltyWorkQuoteDto>.Success(LoyaltyWorkQuoteDto.From(await store.QuoteAsync(input, ct), input.EarnedRewardLineId));

    public static async Task<Response<LoyaltyOrderOutcomeDto>> Handle(ConfirmLoyaltyOrderCommand command,
        ILoyaltyOrderStore store, CancellationToken ct) =>
        Response<LoyaltyOrderOutcomeDto>.Success(await store.ConfirmAsync(new(command.ActorId, command.RequestId,
            command.OrderId, command.QuoteId, command.QuoteRevision), command.PaymentConfirmed, ct));

    public static async Task<Response<LoyaltyOrderOutcomeDto>> Handle(CancelLoyaltyOrderCommand command,
        ILoyaltyOrderStore store, CancellationToken ct) =>
        Response<LoyaltyOrderOutcomeDto>.Success(await store.CancelAsync(new(command.ActorId, command.RequestId,
            command.OrderId, null, command.QuoteRevision), ct));
}
