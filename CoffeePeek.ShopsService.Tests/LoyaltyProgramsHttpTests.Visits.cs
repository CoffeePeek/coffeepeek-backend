using System.Net;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shops.Application.Features.Loyalty;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Moq;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class LoyaltyProgramsHttpTests
{
    [Fact]
    public async Task VisitEndpointsUseTrustedActorAndAreNeverCached()
    {
        await using var f = await Fixture.Start();
        f.Success<LoyaltyShopQrDto>(); f.Success<LoyaltyVisitPreviewDto>(); f.Success<LoyaltyVisitDto>();
        Guid shopId = Guid.NewGuid(), requestId = Guid.NewGuid(), drinkId = Guid.NewGuid(), actorId = Guid.NewGuid();
        foreach (var (path, body) in new (string, object?)[]
        {
            ($"work/shops/{shopId}/qr?actorId={actorId}", null),
            ($"owner/shops/{shopId}/printed-qr?actorId={actorId}", null),
            ("visits/scan", new { shopSlug = "marks", actorId }),
            ("visits", new { requestId, shopId, drinkId, visitToken = "synthetic", actorId })
        })
        {
            var method = body is null ? HttpMethod.Get : HttpMethod.Post;
            using var anonymous = await f.Client.SendAsync(new HttpRequestMessage(method, "/api/loyalty/" + path), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var request = f.Request(method, "/api/loyalty/" + path, body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        Verify<LoyaltyShopQrDto>(new GetLoyaltyPhoneQrQuery(f.Actor, shopId));
        Verify<LoyaltyShopQrDto>(new GetLoyaltyPrintedQrQuery(f.Actor, shopId));
        Verify<LoyaltyVisitPreviewDto>(new ScanLoyaltyQrQuery(f.Actor, "marks", null));
        Verify<LoyaltyVisitDto>(new ConfirmLoyaltyVisitCommand(f.Actor, requestId, shopId, drinkId, "synthetic"));

        void Verify<T>(object command) => f.Bus.Verify(x => x.InvokeAsync<Response<T>>(
            command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task JournalEndpointsUseTrustedActorAndReadThePeriodAsUtc()
    {
        await using var f = await Fixture.Start();
        f.Success<LoyaltyPage<LoyaltyJournalItem>>(); f.Success<LoyaltyJournalSummary>(); f.Success<LoyaltyJournalItem>();
        Guid shopId = Guid.NewGuid(), visitId = Guid.NewGuid(), guestId = Guid.NewGuid(), actorId = Guid.NewGuid();
        var root = $"/api/loyalty/owner/shops/{shopId}/visits";
        foreach (var (path, body) in new (string, object?)[]
        {
            ($"{root}?guestId={guestId}&limit=20&actorId={actorId}", null),
            ($"{root}/summary?from=2026-12-01T00:00:00Z&to=2027-01-01T00:00:00%2B03:00", null),
            ($"{root}/{visitId}/cancel", new { reason = "Ошибка", actorId })
        })
        {
            var method = body is null ? HttpMethod.Get : HttpMethod.Post;
            using var anonymous = await f.Client.SendAsync(new HttpRequestMessage(method, path), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var request = f.Request(method, path, body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        Verify<LoyaltyPage<LoyaltyJournalItem>>(new GetLoyaltyJournalQuery(f.Actor, shopId, guestId, null, 20));
        Verify<LoyaltyJournalSummary>(new GetLoyaltyJournalSummaryQuery(f.Actor, shopId, new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), new(2026, 12, 31, 21, 0, 0, TimeSpan.Zero)));
        Verify<LoyaltyJournalItem>(new CancelLoyaltyStampCommand(f.Actor, shopId, visitId, "Ошибка"));

        void Verify<T>(object command) => f.Bus.Verify(x => x.InvokeAsync<Response<T>>(
            command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task BaristaEndpointsUseTrustedActorAndLimitUsernameLookups()
    {
        await using var f = await Fixture.Start();
        f.Success<LoyaltyBaristaDto[]>(); f.Success<LoyaltyBaristaDto>(); f.Success<LoyaltyWorkInvitationDto[]>(); f.Success<LoyaltyShownVisitDto[]>();
        Guid shopId = Guid.NewGuid(), id = Guid.NewGuid(), actorId = Guid.NewGuid();
        var root = $"/api/loyalty/owner/shops/{shopId}/baristas"; const string work = "/api/loyalty/work";
        foreach (var (path, body) in new (string, object?)[]
        {
            ($"{root}?actorId={actorId}", null), (root, new { userName = "barista", actorId }), ($"{root}/{id}/remove", new { actorId }),
            ($"{work}/invitations?actorId={actorId}", null), ($"{work}/invitations/{id}/accept", new { actorId }), ($"{work}/invitations/{id}/decline", new { actorId }),
            ($"{work}/shops/{shopId}/shown-visits?actorId={actorId}", null)
        })
        {
            var method = body is null ? HttpMethod.Get : HttpMethod.Post;
            using var anonymous = await f.Client.SendAsync(new HttpRequestMessage(method, path), Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
            using var request = f.Request(method, path, body);
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
        }
        Verify<LoyaltyBaristaDto[]>(new GetLoyaltyBaristasQuery(f.Actor, shopId));
        Verify<LoyaltyBaristaDto>(new AddLoyaltyBaristaCommand(f.Actor, shopId, "barista"));
        Verify<LoyaltyBaristaDto[]>(new RemoveLoyaltyBaristaCommand(f.Actor, shopId, id));
        Verify<LoyaltyWorkInvitationDto[]>(new GetLoyaltyWorkInvitationsQuery(f.Actor));
        Verify<LoyaltyWorkInvitationDto[]>(new AnswerLoyaltyWorkInvitationCommand(f.Actor, id, true));
        Verify<LoyaltyWorkInvitationDto[]>(new AnswerLoyaltyWorkInvitationCommand(f.Actor, id, false));
        Verify<LoyaltyShownVisitDto[]>(new GetLoyaltyShownVisitsQuery(f.Actor, shopId));

        HttpStatusCode last = default;
        for (var i = 0; i < 10; i++)
        {
            using var request = f.Request(HttpMethod.Post, root, new { userName = "guess" + i });
            using var response = await f.Client.SendAsync(request, Ct);
            last = response.StatusCode;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, last);

        void Verify<T>(object command) => f.Bus.Verify(x => x.InvokeAsync<Response<T>>(
            command, It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task DraftAcceptsBenefitSettingsByNameAndKeepsDefaultsForTheReleasedAdmin()
    {
        await using var f = await Fixture.Start(); f.Success<LoyaltyOwnerProgramDto>();
        Guid drink = Guid.NewGuid(), point = Guid.NewGuid();
        foreach (var rules in new object[]
        {
            new { name = "Old page", threshold = 6, eligibleDrinkIds = new[] { drink }, rewardDrinkIds = new[] { drink }, pointIds = new[] { point } },
            new { name = "New page", threshold = 4, eligibleDrinkIds = new[] { drink }, rewardDrinkIds = new[] { drink }, pointIds = new[] { point },
                benefitKind = "DrinkDiscount", discountPercent = 25, stampIntervalHours = 5, printedQrStamps = false, stampValidityDays = 60 }
        })
        {
            using var request = f.Request(HttpMethod.Post, $"/api/loyalty/owner/businesses/{Guid.NewGuid()}/programs/drafts", new { requestId = Guid.NewGuid(), rules });
            using var response = await f.Client.SendAsync(request, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Verify("Old page", LoyaltyBenefitKind.FreeDrink, null, 3, true, null);
        Verify("New page", LoyaltyBenefitKind.DrinkDiscount, 25, 5, false, 60);

        void Verify(string name, LoyaltyBenefitKind kind, int? percent, int hours, bool printed, int? days) =>
            f.Bus.Verify(x => x.InvokeAsync<Response<LoyaltyOwnerProgramDto>>(It.Is<CreateLoyaltyProgramCommand>(c => c.Rules.Name == name &&
                c.Rules.BenefitKind == kind && c.Rules.DiscountPercent == percent && c.Rules.StampIntervalHours == hours &&
                c.Rules.PrintedQrStamps == printed && c.Rules.StampValidityDays == days), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }
}
