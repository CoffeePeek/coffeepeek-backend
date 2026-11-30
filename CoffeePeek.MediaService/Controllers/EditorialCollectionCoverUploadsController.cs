using System.Text.Json;
using System.Security.Cryptography;
using CoffeePeek.Contract.Dtos.EditorialCollections;
using CoffeePeek.MediaService.Configuration;
using CoffeePeek.MediaService.Data;
using CoffeePeek.MediaService.Repositories;
using CoffeePeek.MediaService.Responses;
using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoffeePeek.MediaService.Controllers;

[ApiController]
[Authorize(Roles = RoleConsts.Admin + "," + RoleConsts.Moderator)]
[Route("api/photos/editorial-collection-cover/{collectionId:guid}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EditorialCollectionCoverUploadsController(IUserContext user, IPhotoRepository photos,
    IStorageService storage, IUnitOfWork unitOfWork) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Reserve(Guid collectionId, [FromBody] List<EditorialCoverPhotoRequest> requests,
        CancellationToken ct)
    {
        if (collectionId == Guid.Empty || requests is not [{ } request] || request.RequestId == Guid.Empty
            || !PrivateCardPhotoValidation.IsAllowedContentType(request.ContentType)
            || request.SizeBytes is <= 0 or > PrivateCardPhotoValidation.MaxSizeBytes
            || string.IsNullOrWhiteSpace(request.FileName) || request.FileName.Length > 255
            || !EditorialCoverRendering.IsValidCrop(request.Crop))
            return BadRequest(new ErrorResponse("Send one JPEG, PNG or WebP of at most 1 MiB, a valid normalized crop and a nonempty requestId."));
        var type = request.ContentType.ToLowerInvariant();
        var actor = user.GetUserIdOrThrow();
        var id = ReservationId(actor, collectionId, request.RequestId);
        if (await photos.GetByIdAsync(id, ct) is { } existing) return await ReuseAsync(existing, request, collectionId, actor, ct);
        var signed = await storage.GetEditorialCoverUploadUrlAsync(id, type, ct);
        var metadata = PhotoMetadata.Pending(request.FileName, type, signed.StorageKey, request.SizeBytes,
            BucketType.CheckIn, OwnerType.EditorialCollection, collectionId);
        metadata.Id = id;
        metadata.CollectionId = collectionId;
        metadata.EditorialUploadedById = actor;
        metadata.EditorialCropJson = request.Crop == null ? null : JsonSerializer.Serialize(request.Crop);
        photos.Add(metadata);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (ConflictException)
        {
            unitOfWork.ClearTracking();
            var winner = await photos.GetByIdAsync(id, ct);
            if (winner == null) throw;
            return await ReuseAsync(winner, request, collectionId, actor, ct);
        }
        return Ok(Response<List<GenerateUploadUrlResponse>>.Success([new(metadata.Id, signed.Url, metadata.StorageKey)]));
    }

    private async Task<IActionResult> ReuseAsync(PhotoMetadata existing, EditorialCoverPhotoRequest request,
        Guid collectionId, Guid actor, CancellationToken ct)
    {
        var crop = request.Crop == null ? null : JsonSerializer.Serialize(request.Crop);
        if (existing.OwnerType != OwnerType.EditorialCollection || existing.OwnerId != collectionId
            || existing.EditorialUploadedById != actor || existing.CollectionId != collectionId
            || existing.FileName != request.FileName || existing.ContentType != request.ContentType.ToLowerInvariant()
            || existing.SizeBytes != request.SizeBytes || existing.EditorialCropJson != crop
            || existing.Status != PhotoStatus.Pending || existing.CollectionCoverValidatedAtUtc != null || existing.IsExpired)
            return Conflict(new ErrorResponse("Upload request ID was already used; retry the saved draft or use a new upload request ID."));
        var signed = await storage.GetEditorialCoverUploadUrlAsync(existing.Id, existing.ContentType, ct);
        if (signed.StorageKey != existing.StorageKey) throw new InvalidOperationException("Editorial upload key changed.");
        return Ok(Response<List<GenerateUploadUrlResponse>>.Success([new(existing.Id, signed.Url, existing.StorageKey)]));
    }

    private static Guid ReservationId(Guid actor, Guid collectionId, Guid requestId)
    {
        var input = actor.ToByteArray().Concat(collectionId.ToByteArray()).Concat(requestId.ToByteArray()).ToArray();
        return new Guid(SHA256.HashData(input).AsSpan(0, 16));
    }
}
