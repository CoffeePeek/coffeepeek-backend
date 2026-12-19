using CoffeePeek.MediaService.Services;
using CoffeePeek.Shared.Auth.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;
using NpgsqlTypes;
using SkiaSharp;

namespace CoffeePeek.MediaService.Controllers;

/// <summary>Staging only. Reviewed bytes never enter Photos, public storage, a CDN or a public route.</summary>
[ApiController, Authorize(Roles = RoleConsts.Admin)]
[Route("api/photos/private-review/{shopId:guid}/{batchId}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PrivateShopPhotoReviewController(IWebHostEnvironment environment, IConfiguration config) : ControllerBase
{
    const int FileLimit = 2 * 1024 * 1024;
    const int BodyLimit = 3 * FileLimit + 65536;

    string? ReviewConnection(string batchId) =>
        environment.IsStaging() && config.GetValue<bool>("PhotoImportReview:Enabled") &&
        batchId.Length is >= 1 and <= 80 && batchId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            ? config.GetConnectionString("PhotoImportReview") : null;

    [HttpGet("capability")]
    public IActionResult Capability(string batchId) => ReviewConnection(batchId) is {Length: > 0}
        ? Ok(new {success = true, data = new {privateReview = true, maxFileBytes = FileLimit}}) : NotFound();

    [HttpPost, RequestSizeLimit(BodyLimit)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileLimit, MemoryBufferThreshold = FileLimit + 1,
        ValueCountLimit = 3, MultipartHeadersLengthLimit = 2048)]
    public async Task<IActionResult> Stage(Guid shopId, string batchId, CancellationToken ct)
    {
        if (ReviewConnection(batchId) is not {Length: > 0} cs) return NotFound();
        if (Request.Headers["X-CoffeePeek-Photo-Review"] != "1" || !Request.HasFormContentType) return BadRequest();
        var form = await Request.ReadFormAsync(ct);
        if (form.Count != 0 || form.Files.Count != 3 || form.Files.Any(f =>
            f.Name != "files" || f.Length is <= 0 or > FileLimit)) return BadRequest();
        var bytes = new byte[3][];
        var types = new string[3];
        for (var i = 0; i < 3; i++)
        {
            using var memory = new MemoryStream((int)form.Files[i].Length);
            await form.Files[i].CopyToAsync(memory, ct);
            bytes[i] = memory.ToArray();
            using var data = SKData.CreateCopy(bytes[i]);
            using var codec = SKCodec.Create(data);
            var mime = codec?.EncodedFormat switch
            {
                SKEncodedImageFormat.Jpeg => "image/jpeg",
                SKEncodedImageFormat.Png => "image/png",
                SKEncodedImageFormat.Webp => "image/webp",
                _ => null
            };
            if (mime == null || codec == null || codec.Info.Width > 4096 || codec.Info.Height > 4096 ||
                (long)codec.Info.Width * codec.Info.Height > 8_000_000 ||
                !OwnershipEvidenceImage.IsValid(bytes[i])) return BadRequest();
            types[i] = mime;
        }
        await using var db = new NpgsqlConnection(cs);
        await db.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("select media_import_staging.stage_triple($1,$2,$3,$4)",db);
        cmd.Parameters.Add(new NpgsqlParameter<Guid> {TypedValue = shopId});
        cmd.Parameters.Add(new NpgsqlParameter<string> {TypedValue = batchId});
        cmd.Parameters.Add(new NpgsqlParameter {NpgsqlDbType=NpgsqlDbType.Array | NpgsqlDbType.Bytea, Value=bytes});
        cmd.Parameters.Add(new NpgsqlParameter {NpgsqlDbType=NpgsqlDbType.Array | NpgsqlDbType.Text, Value=types});
        return await cmd.ExecuteScalarAsync(ct) is true ? Ok(new {success = true, data = new {staged = true}}) : NotFound();
    }

    [HttpGet("{position:int:range(1,3)}")]
    public async Task<IActionResult> Get(Guid shopId, string batchId, int position, CancellationToken ct)
    {
        if (ReviewConnection(batchId) is not {Length: > 0} cs) return NotFound();
        await using var db = new NpgsqlConnection(cs);
        await db.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand("select body,mime from media_import_staging.read_review($1,$2,$3)",db);
        cmd.Parameters.Add(new NpgsqlParameter<Guid> {TypedValue = shopId});
        cmd.Parameters.Add(new NpgsqlParameter<string> {TypedValue = batchId});
        cmd.Parameters.Add(new NpgsqlParameter<short> {TypedValue = (short)position});
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return NotFound();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        return File(reader.GetFieldValue<byte[]>(0),reader.GetString(1));
    }
}
