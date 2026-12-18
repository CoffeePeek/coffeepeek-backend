using System.Net;
using System.Text.Json;
using CoffeePeek.Shared.Auth.Constants;
using CoffeePeek.ShopsService.Controllers;

namespace CoffeePeek.ShopsService.Tests;

public sealed partial class DiscoveryHttpContractTests
{
    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(RoleConsts.User, HttpStatusCode.Forbidden)]
    [InlineData(RoleConsts.Moderator, HttpStatusCode.Forbidden)]
    public async Task Photo_import_receipts_require_admin_before_accessing_storage(string? role, HttpStatusCode status)
    {
        if (role != null) Authenticate(Guid.NewGuid(), role);
        using var response = await client.GetAsync($"/api/admin/shops/{Guid.NewGuid()}/photo-imports",
            TestContext.Current.CancellationToken);
        Assert.Equal(status, response.StatusCode);
    }

    [Fact]
    public void Photo_import_receipts_expose_only_the_admin_tracking_fields()
    {
        var ended = new AdminImportedPhoto(Guid.NewGuid(), "yandex_maps", "batch-one", 2,
            DateTime.UnixEpoch, false, DateTime.UnixEpoch, "withdrawn");
        var json = JsonSerializer.SerializeToElement(new AdminImportedPhotoList([ended]),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var item = json.GetProperty("items")[0];
        Assert.Equal(new[] { "assetId", "batchId", "displayEligible", "endReason", "endedAtUtc",
            "expiresAtUtc", "position", "source" }, item.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("yandex_maps", item.GetProperty("source").GetString());
        Assert.False(item.GetProperty("displayEligible").GetBoolean());
    }
}
