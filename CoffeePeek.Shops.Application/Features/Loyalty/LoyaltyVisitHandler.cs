using CoffeePeek.Shared.Kernel.Response;
using Wolverine.Attributes;

namespace CoffeePeek.Shops.Application.Features.Loyalty;

/// <summary>The store owns the transaction, so the middleware must not open another one.</summary>
[NonTransactional]
public static class LoyaltyVisitHandler
{
    public static async Task<Response<LoyaltyShopQrDto>> Handle(GetLoyaltyPhoneQrQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyShopQrDto>.Success(await store.PhoneQrAsync(request, ct));

    public static async Task<Response<LoyaltyShownVisitDto[]>> Handle(GetLoyaltyShownVisitsQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyShownVisitDto[]>.Success(await store.ShownVisitsAsync(request, ct));

    public static async Task<Response<LoyaltyShopQrDto>> Handle(GetLoyaltyPrintedQrQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyShopQrDto>.Success(await store.PrintedQrAsync(request, ct));

    public static async Task<Response<LoyaltyVisitPreviewDto>> Handle(ScanLoyaltyQrQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyVisitPreviewDto>.Success(await store.ScanAsync(request, ct));

    public static async Task<Response<LoyaltyVisitDto>> Handle(ConfirmLoyaltyVisitCommand request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyVisitDto>.Success(await store.ConfirmAsync(request, ct));

    public static async Task<Response<LoyaltyPage<LoyaltyJournalItem>>> Handle(GetLoyaltyJournalQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyPage<LoyaltyJournalItem>>.Success(await store.JournalAsync(request, ct));

    public static async Task<Response<LoyaltyJournalSummary>> Handle(GetLoyaltyJournalSummaryQuery request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyJournalSummary>.Success(await store.SummaryAsync(request, ct));

    public static async Task<Response<LoyaltyJournalItem>> Handle(CancelLoyaltyStampCommand request,
        ILoyaltyVisitStore store, CancellationToken ct) =>
        Response<LoyaltyJournalItem>.Success(await store.CancelStampAsync(request, ct));
}
