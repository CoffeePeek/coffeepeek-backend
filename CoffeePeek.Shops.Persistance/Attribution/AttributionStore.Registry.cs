using System.Text.Json;
using CoffeePeek.Contract.Dtos.Attribution;
using CoffeePeek.Shops.Application.Features.Attribution;
using CoffeePeek.Shops.Domain.Aggregates.AttributionAggregate;
using Microsoft.EntityFrameworkCore;
namespace CoffeePeek.Shops.Persistance.Attribution;

public sealed partial class AttributionStore
{
    public Task<AttributionResult<AttributionPublisherDto>> CreatePublisherAsync(AttributionCreatePublisherRequest request, AttributionCall call, CancellationToken ct)
    {
        var actor = Actor(call);
        AttributionRules.Require(AttributionRules.Sources.Contains(request.Source) && request.Source is not "unknown" and not "coffeepeek_user");
        var name = AttributionRules.Text(request.Name);
        var url = AttributionRules.ProfileUrl(request.Source, request.ProfileUrl);
        return ExecuteAsync("publisher:" + actor, request, call, () =>
        {
            var row = new AcquisitionPublisher { Source = request.Source, Name = name, ProfileUrl = url, CreatedAtUtc = Now };
            db.Add(row);
            Audit(actor, row.Id, "publisher_created");
            return Task.FromResult(Map(row));
        }, ct);
    }
    public Task<AttributionResult<AttributionCampaignDto>> CreateCampaignAsync(AttributionCreateCampaignRequest request, AttributionCall call, CancellationToken ct)
    {
        var actor = Actor(call);
        var code = AttributionRules.Code(request.Code);
        var name = AttributionRules.Text(request.Name);
        return ExecuteAsync("campaign:" + actor, request, call, () =>
        {
            var row = new AcquisitionCampaign { Code = code, Name = name, CreatedAtUtc = Now };
            db.Add(row);
            Audit(actor, row.Id, "campaign_created");
            return Task.FromResult(Map(row));
        }, ct, lockKeys: "campaign-code:" + code);
    }
    public async Task<AttributionPublisherDto> PatchPublisherAsync(Guid id, AttributionPatchPublisherRequest request, long revision, Guid actor, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockActorAsync(actor, ct);
        await LockAsync("publisher:" + id, ct);
        var row = await db.Set<AcquisitionPublisher>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new AttributionException("Publisher not found.", 404, "RESOURCE_NOT_FOUND");
        Revision(row.Revision, revision);
        var name = PatchText(request.Name);
        var state = PatchText(request.State, 16);
        if (state is not null)
            AttributionRules.Require(state is "active" or "archived");
        AttributionRules.Require(name is not null || state is not null || request.ProfileUrl.ValueKind != JsonValueKind.Undefined);
        var url = row.ProfileUrl;
        if (request.ProfileUrl.ValueKind != JsonValueKind.Undefined)
        {
            AttributionRules.Require(request.ProfileUrl.ValueKind is JsonValueKind.String or JsonValueKind.Null);
            url = AttributionRules.ProfileUrl(row.Source, request.ProfileUrl.ValueKind == JsonValueKind.Null ? null : request.ProfileUrl.GetString());
        }
        if ((name ?? row.Name) != row.Name || (state ?? row.State) != row.State || url != row.ProfileUrl)
        {
            row.Name = name ?? row.Name;
            row.State = state ?? row.State;
            row.ProfileUrl = url;
            row.Revision++;
            Audit(actor, row.Id, "publisher_updated");
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Map(row);
    }
    public async Task<AttributionCampaignDto> PatchCampaignAsync(Guid id, AttributionPatchCampaignRequest request, long revision, Guid actor, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockActorAsync(actor, ct);
        await LockAsync("campaign:" + id, ct);
        var row = await db.Set<AcquisitionCampaign>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new AttributionException("Campaign not found.", 404, "RESOURCE_NOT_FOUND");
        Revision(row.Revision, revision);
        var name = PatchText(request.Name);
        var state = PatchText(request.State, 16);
        AttributionRules.Require(name is not null || state is not null);
        if (state is not null)
            AttributionRules.Require(state is "active" or "archived");
        if ((name ?? row.Name) != row.Name || (state ?? row.State) != row.State)
        {
            row.Name = name ?? row.Name;
            row.State = state ?? row.State;
            row.Revision++;
            Audit(actor, row.Id, "campaign_updated");
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return Map(row);
    }
    public async Task<AttributionPage<AttributionPublisherDto>> ListPublishersAsync(AttributionListQuery q, CancellationToken ct)
    {
        AttributionRules.Page(q);
        var query = db.Set<AcquisitionPublisher>().AsNoTracking();
        if (q.State is not null)
            query = query.Where(x => x.State == q.State);
        if (q.Source is not null)
            query = query.Where(x => x.Source == q.Source);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(x => new AttributionPublisherDto(x.Id, x.Source, x.Name, x.ProfileUrl, x.State, x.Revision, x.CreatedAtUtc)).ToArrayAsync(ct);
        return new(rows, count, (int)Math.Ceiling((double)count / q.PageSize), q.Page, q.PageSize);
    }
    public async Task<AttributionPage<AttributionCampaignDto>> CampaignsAsync(AttributionListQuery q, CancellationToken ct)
    {
        AttributionRules.Page(q);
        var query = db.Set<AcquisitionCampaign>().AsNoTracking();
        if (q.State is not null)
            query = query.Where(x => x.State == q.State);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize)
            .Select(x => new AttributionCampaignDto(x.Id, x.Code, x.Name, x.State, x.Revision, x.CreatedAtUtc)).ToArrayAsync(ct);
        return new(rows, count, (int)Math.Ceiling((double)count / q.PageSize), q.Page, q.PageSize);
    }
    public Task<AttributionResult<AttributionLinkDto>> CreateLinkAsync(AttributionCreateLinkRequest request, AttributionCall call, CancellationToken ct)
    {
        var actor = Actor(call);
        AttributionRules.Source(request.Source, request.Medium, request.Placement);
        AttributionRules.Text(request.Title);
        AttributionRules.Destination(request.Destination);
        return ExecuteAsync("link:" + actor, request, call, async () =>
        {
            if (request.PublisherAccountId.HasValue && !await db.Set<AcquisitionPublisher>().AnyAsync(x => x.Id == request.PublisherAccountId && x.Source == request.Source && x.State == "active", ct))
                throw new AttributionException("Publisher does not match the source.");
            if (request.CampaignId.HasValue && !await db.Set<AcquisitionCampaign>().AnyAsync(x => x.Id == request.CampaignId && x.State == "active", ct))
                throw new AttributionException("Campaign is unavailable.");
            AttributionRules.Require(request.ExpiresAtUtc is null || request.ExpiresAtUtc > Now);
            var canonicalPath = await destinations.ResolveAsync(request.Destination, ct);
            var source = new AttributionSourceDto(request.Source, request.Medium, request.CampaignId, request.PublisherAccountId, request.Placement);
            var row = new AcquisitionLink
            {
                Code = AttributionSecrets.Token(),
                Title = request.Title.Trim(),
                CanonicalPath = canonicalPath,
                DestinationJson = Serialize(request.Destination),
                SourceJson = Serialize(source),
                Source = request.Source,
                CampaignId = request.CampaignId,
                PublisherAccountId = request.PublisherAccountId,
                CreatedAtUtc = Now,
                ExpiresAtUtc = request.ExpiresAtUtc?.ToUniversalTime()
            };
            db.Add(row);
            Audit(actor, row.Id, "link_created");
            return await MapAsync(row, null, ct);
        }, ct);
    }
    public Task<AttributionResult<AttributionLinkDto>> CreateShareAsync(AttributionShareRequest request, AttributionCall call, CancellationToken ct)
    {
        var actor = Actor(call);
        AttributionRules.Destination(request.Destination);
        AttributionRules.Require(AttributionRules.SharePlacements.Contains(request.Placement));
        return ExecuteAsync("share:" + actor, request, call, async () =>
        {
            var canonicalPath = await destinations.ResolveAsync(request.Destination, ct);
            var source = new AttributionSourceDto("coffeepeek_user", "referral", null, null, request.Placement);
            var row = new AcquisitionLink { Code = AttributionSecrets.Token(), Kind = "user_share", Title = "Shared " + request.Destination.Kind, CanonicalPath = canonicalPath, DestinationJson = Serialize(request.Destination), SourceJson = Serialize(source), Source = source.Source, CreatedAtUtc = Now };
            var share = new AcquisitionShare { LinkId = row.Id, OwnerUserId = actor, CreatedAtUtc = Now };
            db.Add(row);
            db.Add(share);
            // Functional sharing must work even when analytics or Account is unavailable.
            if (options.Value.AnalyticsEnabled && !string.IsNullOrEmpty(call.ObserverToken))
            {
                try
                {
                    var hash = AttributionSecrets.Hash(call.ObserverToken);
                    var observer = await db.Set<AttributionObserver>().SingleOrDefaultAsync(x => x.TokenHash == hash, ct);
                    if (observer is not null && observer.UserId == actor && observer.RevokedAtUtc is null && observer.AllowedUntilUtc > Now && observer.CreatedAtUtc.AddDays(90) > Now)
                    {
                        var context = Read<AttributionClientContext>(observer.ContextJson);
                        var authorization = await PermissionAsync(context, actor, ct);
                        if (authorization?.PreferenceRevision != observer.PermissionRevision)
                            return await MapAsync(row, share.Id, ct);
                        var incoming = await CurrentSourceAsync(observer.Id, ct);
                        await EventAsync("share_link_created", "share:" + share.Id, observer, context, incoming.Source, incoming.Method, actor, new()
                        {
                            ["share_id"] = share.Id.ToString(),
                            ["link_id"] = row.Id.ToString(),
                            ["placement"] = request.Placement
                        }, ct);
                    }
                }
                catch (AttributionException) {/* Sharing remains functional; no analytics event is queued. */}
            }
            return await MapAsync(row, share.Id, ct);
        }, ct);
    }
    public async Task<AttributionPage<AttributionLinkDto>> LinksAsync(AttributionListQuery q, CancellationToken ct)
    {
        AttributionRules.Page(q);
        var query = db.Set<AcquisitionLink>().AsNoTracking();
        if (q.State is not null)
            query = query.Where(x => x.State == q.State);
        if (q.Source is not null)
            query = query.Where(x => x.Source == q.Source);
        if (q.Kind is not null)
            query = query.Where(x => x.Kind == q.Kind);
        if (q.CampaignId.HasValue)
            query = query.Where(x => x.CampaignId == q.CampaignId);
        if (q.PublisherAccountId.HasValue)
            query = query.Where(x => x.PublisherAccountId == q.PublisherAccountId);
        var count = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Skip((q.Page - 1) * q.PageSize).Take(q.PageSize).ToArrayAsync(ct);
        var ids = rows.Select(x => x.Id).ToArray();
        var shares = await db.Set<AcquisitionShare>().AsNoTracking().Where(x => ids.Contains(x.LinkId)).ToDictionaryAsync(x => x.LinkId, ct);
        var result = new List<AttributionLinkDto>();
        foreach (var row in rows)
            result.Add(await MapAsync(row, shares.GetValueOrDefault(row.Id)?.Id, ct));
        return new(result.ToArray(), count, (int)Math.Ceiling((double)count / q.PageSize), q.Page, q.PageSize);
    }
    public async Task<AttributionLinkDto> LinkAsync(Guid id, CancellationToken ct)
    {
        var row = await db.Set<AcquisitionLink>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new AttributionException("Link not found.", 404, "LINK_NOT_FOUND");
        var share = await db.Set<AcquisitionShare>().AsNoTracking().SingleOrDefaultAsync(x => x.LinkId == id, ct);
        return await MapAsync(row, share?.Id, ct, share?.OwnerUserId);
    }
    public async Task<AttributionLinkDto> PatchLinkAsync(Guid id, AttributionPatchLinkRequest request, long revision, Guid actor, CancellationToken ct)
    {
        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        await LockActorAsync(actor, ct);
        await LockAsync("link:" + id, ct);
        var row = await db.Set<AcquisitionLink>().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new AttributionException("Link not found.", 404, "LINK_NOT_FOUND");
        Revision(row.Revision, revision);
        var title = PatchText(request.Title);
        var state = PatchText(request.State, 16);
        AttributionRules.Require(title is not null || state is not null || request.TrackingEnabled.ValueKind != JsonValueKind.Undefined);
        if (state is not null)
            AttributionRules.Require(state is "active" or "archived" or "revoked");
        AttributionRules.Require(row.State != "revoked" || state is null or "revoked", "Revocation is terminal.");
        bool? tracking = null;
        if (request.TrackingEnabled.ValueKind != JsonValueKind.Undefined)
        {
            AttributionRules.Require(request.TrackingEnabled.ValueKind is JsonValueKind.True or JsonValueKind.False);
            tracking = request.TrackingEnabled.GetBoolean();
        }
        if ((title ?? row.Title) != row.Title || (state ?? row.State) != row.State || (tracking ?? row.TrackingEnabled) != row.TrackingEnabled)
        {
            row.Title = title ?? row.Title;
            row.State = state ?? row.State;
            row.TrackingEnabled = tracking ?? row.TrackingEnabled;
            row.Revision++;
            Audit(actor, row.Id, "link_updated");
        }
        await db.SaveChangesAsync(ct);
        if (tx is not null)
            await tx.CommitAsync(ct);
        return await LinkAsync(id, ct);
    }
    public async Task<AttributionResolveDto> ResolveAsync(string code, CancellationToken ct)
    {
        var link = await CodeAsync(code, false, ct);
        var destination = Read<AttributionDestinationDto>(link.DestinationJson);
        return new(destination, await destinations.ResolveAsync(destination, ct), link.TrackingEnabled);
    }
}
