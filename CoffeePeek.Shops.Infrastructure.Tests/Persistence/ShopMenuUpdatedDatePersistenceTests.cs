using CoffeePeek.Shops.Domain.Aggregates.MenuAggregate;
using CoffeePeek.Shops.Persistance.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CoffeePeek.Shops.Infrastructure.Tests.Persistence;

public sealed class ShopMenuUpdatedDatePersistenceTests
{
    [Fact]
    public async Task ProductionInterceptor_KeepsDateOnTechnicalSaveAndPersistsContentChange()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new DbContextOptionsBuilder<ShopsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(new CheckInAuditInterceptor()).Options;
        var published = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var menu = ShopMenu.Create(Guid.NewGuid());
        menu.AddPhotos([ShopMenuPhoto.Create("menu.jpg", "image/jpeg", "menu/1", 100)]);
        menu.UpdatedAtUtc = published;
        await using (var seed = new ShopsDbContext(options))
        {
            seed.ShopMenus.Add(menu);
            await seed.SaveChangesAsync(ct);
        }

        await using (var ocr = new ShopsDbContext(options))
        {
            (await ocr.ShopMenus.SingleAsync(ct)).MarkParseFailed("provider failed");
            await ocr.SaveChangesAsync(ct);
        }
        await using (var verify = new ShopsDbContext(options))
            Assert.Equal(published, (await verify.ShopMenus.SingleAsync(ct)).UpdatedAtUtc);

        await using (var edit = new ShopsDbContext(options))
        {
            (await edit.ShopMenus.Include(m => m.Photos).SingleAsync(ct)).RemovePhotos([menu.Photos.Single().Id]);
            await edit.SaveChangesAsync(ct);
        }
        await using (var verify = new ShopsDbContext(options))
            Assert.True((await verify.ShopMenus.SingleAsync(ct)).UpdatedAtUtc > published);
    }
}
