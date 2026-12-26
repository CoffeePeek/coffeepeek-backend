namespace CoffeePeek.Shops.Application.Features.Loyalty;

public interface ILoyaltyVisitStore
{
    Task<LoyaltyShopQrDto> PhoneQrAsync(GetLoyaltyPhoneQrQuery query, CancellationToken ct);
    Task<LoyaltyShopQrDto> PrintedQrAsync(GetLoyaltyPrintedQrQuery query, CancellationToken ct);
    Task<LoyaltyVisitPreviewDto> ScanAsync(ScanLoyaltyQrQuery query, CancellationToken ct);
    Task<LoyaltyVisitDto> ConfirmAsync(ConfirmLoyaltyVisitCommand command, CancellationToken ct);
}
