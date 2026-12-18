using System;
using System.Collections.Generic;
using System.Linq;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.TemporaryCovers;

namespace CoffeePeek.Shops.Application.Tests.Features.Admin.Shops;

public class TemporaryShopPhotoSetPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Shop = new("11111111-1111-1111-1111-111111111111");
    private const string Branch = "https://yandex.by/maps/org/sample/123456/";
    private readonly TemporaryShopPhotoGrant[] _photos = Enumerable.Range(1, 3).Select(position =>
        new TemporaryShopPhotoGrant(new CoverGrant(Shop, "batch-79", new string((char)('0'+position),64), Guid.NewGuid(),
            $"rights:{position}", Branch, "Studio", Now.AddDays(1)), position, TemporaryShopPhotoSetPolicy.YandexMaps)).ToArray();

    private IReadOnlyDictionary<string, TemporaryShopPhotoRights> Rights(IEnumerable<TemporaryShopPhotoGrant> photos) =>
        photos.ToDictionary(photo => photo.Grant.RightsId, photo => new TemporaryShopPhotoRights(new VerifiedCoverRights(
            photo.Grant.RightsId,Shop,photo.Grant.Sha256,Branch,"Studio",Now.AddDays(2),true,true),photo.Source));

    private CoverReviewOutcome Review(TemporaryShopPhotoGrant[]? photos = null, int? count = 0, bool published = true,
        long revision = 2, PermanentCoverEvidence permanent = PermanentCoverEvidence.Absent,
        TemporaryShopPhotoSetReceipt? previous = null, TemporaryShopPhotoSetReceipt? current = null,
        IReadOnlyDictionary<string, TemporaryShopPhotoRights>? rights = null) =>
        TemporaryShopPhotoSetPolicy.ReviewYandexThree(Shop,"batch-79",Branch,photos ?? _photos,rights ?? Rights(_photos),
            published,count,permanent,2,revision,previous,current,Now);

    [Fact]
    public void Complete_verified_zero_photo_set_is_the_only_attach()
    {
        Assert.Equal(CoverReviewOutcome.Attach,Review());
        Assert.Equal(CoverReviewOutcome.Reject,Review(_photos.Take(2).ToArray()));
        Assert.Equal(CoverReviewOutcome.Reject,Review(_photos[..2].Append(_photos[2] with { Position = 2 }).ToArray()));
        Assert.Equal(CoverReviewOutcome.Reject,Review(_photos[..2].Append(_photos[2] with
            { Grant = _photos[2].Grant with { Sha256 = _photos[1].Grant.Sha256 } }).ToArray()));
        Assert.Equal(CoverReviewOutcome.Reject,Review(rights:Rights(_photos.Take(2))));
        Assert.Equal(CoverReviewOutcome.Reject,Review(published:false));
        Assert.Equal(CoverReviewOutcome.Reject,Review(count:null));
        Assert.Equal(CoverReviewOutcome.Conflict,Review(count:1));
        Assert.Equal(CoverReviewOutcome.KeepPermanent,Review(count:1,permanent:PermanentCoverEvidence.Present));
        Assert.Equal(CoverReviewOutcome.StaleInventory,Review(revision:3));
    }

    [Fact]
    public void Exact_live_replay_cannot_write_again_or_revive_ended_set()
    {
        var current = new TemporaryShopPhotoSetReceipt(_photos.Reverse().ToArray(),false);
        Assert.Equal(CoverReviewOutcome.AlreadyApplied,Review(count:3,revision:3,previous:current,current:current));
        Assert.Equal(CoverReviewOutcome.Suppressed,Review(previous:current with { HasEnded = true }));
        Assert.Equal(CoverReviewOutcome.Suppressed,Review(previous:current));
        Assert.Equal(CoverReviewOutcome.Conflict,Review(count:1,previous:current,current:current));
    }
}
