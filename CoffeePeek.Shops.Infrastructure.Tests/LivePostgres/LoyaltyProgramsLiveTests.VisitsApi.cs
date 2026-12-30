using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeePeek.Shops.Domain.Aggregates.LoyaltyAggregate;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.LivePostgres;

public sealed partial class LoyaltyProgramsLiveTests
{
    [Fact]
    public async Task GuestStampThroughRealGatewayAndGeneratedHandlersSurvivesALostAnswer()
    {
        var s = await Setup(); Guid guest = Guid.NewGuid(), stranger = Guid.NewGuid(); var shopId = s.Seed.Shop.Id; var shopSlug = s.Seed.Shop.PublicSlug;
        await using var host = await LoyaltyFixtureHost.StartAsync(fixture, clock, new HashSet<Guid> { s.Seed.Owner, guest, stranger }, Ct);
        using var owner = host.Client(s.Seed.Owner); using var visitor = host.Client(guest); using var outsider = host.Client(stranger);
        using var anonymous = host.Client();

        var phone = await LoyaltyFixtureHost.DataAsync(owner, $"{Api}/work/shops/{shopId}/qr", null, Ct);
        var printed = await LoyaltyFixtureHost.DataAsync(owner, $"{Api}/owner/shops/{shopId}/printed-qr", null, Ct);
        Assert.Equal(JsonValueKind.Null, printed.GetProperty("expiresAtUtc").ValueKind);
        using var deniedPhone = await outsider.GetAsync($"{Api}/work/shops/{shopId}/qr", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedPhone.StatusCode);
        using var deniedAnonymous = await anonymous.PostAsJsonAsync($"{Api}/visits/scan", new { shopSlug }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedAnonymous.StatusCode);

        var code = System.Web.HttpUtility.ParseQueryString(new Uri(phone.GetProperty("url").GetString()!).Query)["qr"];
        var scan = await LoyaltyFixtureHost.DataAsync(visitor, $"{Api}/visits/scan", new { shopSlug, code }, Ct);
        Assert.Equal(shopId, scan.GetProperty("shopId").GetGuid());
        Assert.Equal("Ready", scan.GetProperty("status").GetString());
        Assert.Equal("FreeDrink", scan.GetProperty("benefitKind").GetString());
        var body = new { requestId = Guid.NewGuid(), shopId, drinkId = scan.GetProperty("suggestedDrinkId").GetGuid(),
            visitToken = scan.GetProperty("visitToken").GetString() };
        using var interrupted = host.Client(guest, new LoseSuccessfulResponse());
        await Assert.ThrowsAsync<HttpRequestException>(() => interrupted.PostAsJsonAsync($"{Api}/visits", body, Ct));
        var visit = await LoyaltyFixtureHost.DataAsync(visitor, $"{Api}/visits", body, Ct);
        Assert.Equal(("Stamp", 1), (visit.GetProperty("result").GetString(), visit.GetProperty("stamps").GetInt32()));

        using var again = await visitor.PostAsJsonAsync($"{Api}/visits", body with { requestId = Guid.NewGuid() }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("STAMP_LIMIT", await again.Content.ReadAsStringAsync(Ct));

        var journal = $"{Api}/owner/shops/{shopId}/visits";
        var entry = Assert.Single((await LoyaltyFixtureHost.DataAsync(owner, journal, null, Ct)).GetProperty("items").EnumerateArray());
        Assert.Equal(("Phone", true), (entry.GetProperty("qr").GetString(), entry.GetProperty("canCancel").GetBoolean()));
        using var deniedJournal = await visitor.GetAsync(journal, Ct);
        Assert.Equal(HttpStatusCode.NotFound, deniedJournal.StatusCode);
        var cancelled = await LoyaltyFixtureHost.DataAsync(owner, $"{journal}/{entry.GetProperty("visitId").GetGuid()}/cancel", new { reason = "Ошибка" }, Ct);
        Assert.Equal("Ошибка", cancelled.GetProperty("cancellation").GetProperty("reason").GetString());
        var period = $"from={clock.Now.AddDays(-1):yyyy-MM-ddTHH:mm:ssZ}&to={clock.Now.AddDays(1):yyyy-MM-ddTHH:mm:ssZ}";
        var summary = await LoyaltyFixtureHost.DataAsync(owner, $"{journal}/summary?{period}", null, Ct);
        Assert.Equal((0, 1), (summary.GetProperty("stamps").GetInt32(), summary.GetProperty("cancelledStamps").GetInt32()));

        await using var db = fixture.Context(false);
        Assert.Single(await db.Set<LoyaltyVisit>().Where(x => x.BusinessId == s.Business.BusinessId).ToArrayAsync(Ct));
    }
}
