using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.ShopsService.Controllers;

public sealed record AdminImportedPhoto(Guid AssetId, string Source, string BatchId, int Position,
    DateTime ExpiresAtUtc, bool DisplayEligible, DateTime? EndedAtUtc, string? EndReason);
public sealed record AdminImportedPhotoList(IReadOnlyList<AdminImportedPhoto> Items);

/// <summary>Import receipts are not permanent gallery photos. No source, rights or media URL is disclosed.</summary>
[ApiController]
[Route("api/admin/shops")]
[Authorize(Policy = RoleConsts.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminShopPhotoImportsController(ShopsDbContext db) : ControllerBase
{
    [HttpGet("{id:guid}/photo-imports")]
    [ProducesResponseType<Response<AdminImportedPhotoList>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
    {
        if (!await db.Shops.AnyAsync(s => s.Id == id, ct)) return NotFound();
        var rows = await db.Database.SqlQuery<AdminImportedPhoto>($"""
            SELECT "AssetId", "Source", "BatchId", "Position"::integer AS "Position",
                   "ExpiresAtUtc", "DisplayEligible", "EndedAtUtc", "EndReason"
              FROM public."YandexShopPhotoImportStatus"
             WHERE "ShopId" = {id}
             ORDER BY "AttachedAtUtc" DESC, "BatchId", "Position"
            """).ToListAsync(ct);
        return Ok(Response<AdminImportedPhotoList>.Success(new(rows)));
    }
}
