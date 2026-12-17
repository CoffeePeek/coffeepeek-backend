using CoffeePeek.Contract.Dtos.EditorialCollections;
namespace CoffeePeek.Shops.Application.Features.EditorialCollections;

public interface IEditorialCollectionsStore
{
    Task<EditorialCollectionAdminPage> ListAdminAsync(string? query, string? status, string? scope, Guid? cityId, int page, int pageSize, CancellationToken ct);
    Task<EditorialCollectionAdminDto?> GetAdminAsync(Guid id, CancellationToken ct);
    Task<EditorialCollectionRevisionDto?> PreviewAsync(Guid id, Guid? revisionId, CancellationToken ct);
    Task<EditorialCollectionHistoryDto[]> HistoryAsync(Guid id, CancellationToken ct);
    Task<EditorialCollectionShopOptionsPage> ShopOptionsAsync(string? query, Guid? cityId, string? cursor, int limit, CancellationToken ct);
    Task<EditorialCollectionAdminDto> CreateAsync(Guid actor, CreateEditorialCollectionRequest request, CancellationToken ct);
    Task<EditorialCollectionAdminDto> SaveAsync(Guid actor, Guid id, SaveEditorialCollectionRequest request, CancellationToken ct);
    Task<EditorialCollectionAdminDto> PublishAsync(Guid actor, Guid id, PublishEditorialCollectionRequest request, CancellationToken ct);
    Task<EditorialCollectionAdminDto> HideAsync(Guid actor, Guid id, EditorialCollectionTransitionRequest request, CancellationToken ct);
    Task<EditorialCollectionAdminDto> ShowAsync(Guid actor, Guid id, EditorialCollectionTransitionRequest request, CancellationToken ct);
    Task<EditorialCollectionPage> ListPublicAsync(string? citySlug, bool includeGlobal, string? cursor, int limit, string locale, CancellationToken ct);
    Task<EditorialCollectionPublicDetail?> GetPublicAsync(string slug, int limit, string locale, CancellationToken ct);
    Task<EditorialCollectionPublicItemsPage?> PublicItemsAsync(string slug, string? cursor, int limit, string locale, CancellationToken ct);
    Task<EditorialCollectionCoverAccess?> AdminCoverAsync(Guid id, Guid photoId, string variant, CancellationToken ct);
    Task<EditorialCollectionCoverAccess?> PublicCoverAsync(string slug, Guid photoId, string variant, CancellationToken ct);
    Task<bool> IsCoverReferencedAsync(Guid collectionId, Guid photoId, CancellationToken ct);
}
