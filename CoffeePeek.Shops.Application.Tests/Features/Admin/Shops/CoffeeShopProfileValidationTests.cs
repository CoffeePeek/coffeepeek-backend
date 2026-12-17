using System.Collections.Generic;
using System.Linq;
using CoffeePeek.Shops.Domain.Aggregates.ShopTagAggregate;
using CoffeePeek.Shared.Kernel.Geocoding;
using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Contract.Dtos.Schedule;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Shared.Domain.Interfaces.Infrastructure;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shops.Application.Features.Admin.Shops;
using CoffeePeek.Shops.Application.Features.CoffeeShop.ShopProfile;
using CoffeePeek.Shops.Application.Features.Owner;
using CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;
using ContractPriceRange = CoffeePeek.Contract.Enums.PriceRange;
using DomainCoffeeShop = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShop;
using DomainCoffeeShopStatus = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.CoffeeShopStatus;
using DomainPriceRange = CoffeePeek.Shops.Domain.Aggregates.CoffeeShopAggregate.PriceRange;

namespace CoffeePeek.Shops.Application.Tests.Features.Admin.Shops;

public class CoffeeShopProfileValidationTests
{
    private readonly Mock<ICoffeeShopRepository> _shops = new();
    private readonly Mock<IQueryCityRepository> _cities = new();
    private readonly Mock<IQueryEquipmentRepository> _equipment = new();
    private readonly Mock<IQueryCoffeeBeanRepository> _beans = new();
    private readonly Mock<IQueryRoasterRepository> _roasters = new();
    private readonly Mock<IQueryBrewMethodRepository> _brew = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly Mock<IMessageBus> _bus = new();
    private readonly CancellationToken _ct = CancellationToken.None;
    private readonly IOptions<MediaPublicUrlOptions> _media = Options.Create(new MediaPublicUrlOptions
    {
        PublicEndpoint = "https://cdn.example.com",
        ShopBucketName = "shops"
    });

    [Fact]
    public async Task Owner_FactualChanges_PreserveEditorialAssignmentAndAdvanceRevision()
    {
        var shop = NewShop();
        var owner = Guid.NewGuid();
        var editorial = Guid.NewGuid();
        shop.SetTags([editorial, ShopTagIds.ToGo], Guid.NewGuid());
        var assignment = shop.ShopTags.Single(tag => tag.TagId == editorial);
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, owner, _ct)).ReturnsAsync(shop);
        var tags = new Mock<IQueryShopTagRepository>();
        tags.Setup(x => x.GetActiveAsync(_ct)).ReturnsAsync([
            ShopTag.CreateWithId(ShopTagIds.ToGo, "to_go", "Takeaway", null, 0),
            ShopTag.CreateWithId(ShopTagIds.PetFriendly, "pet_friendly", "Pets welcome", null, 1)
        ]);

        await WriteOwner(shop, owner, tags.Object, [ShopTagIds.PetFriendly], ContractPriceRange.Expensive,
            DomainCoffeeShopStatus.TemporarilyClosed);

        shop.PriceRange.Should().Be(DomainPriceRange.Expensive);
        shop.Status.Should().Be(DomainCoffeeShopStatus.TemporarilyClosed);
        shop.ShopTags.Select(x => x.TagId).Should().BeEquivalentTo(new[] { editorial, ShopTagIds.PetFriendly });
        shop.ShopTags.Single(tag => tag.TagId == editorial).Should().BeSameAs(assignment);
        shop.ProfileRevision.Should().Be(1);
    }

    [Fact]
    public async Task Owner_CannotWriteAnotherShopOrClassifyOwnShopAsSpecialtyDirectly()
    {
        var shop = NewShop();
        var owner = Guid.NewGuid();
        var tags = new Mock<IQueryShopTagRepository>(MockBehavior.Strict);
        await FluentActions.Awaiting(() => WriteOwner(shop, owner, tags.Object, [ShopTagIds.Specialty]))
            .Should().ThrowAsync<NotFoundException>();

        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, owner, _ct)).ReturnsAsync(shop);
        tags.Setup(x => x.GetActiveAsync(_ct)).ReturnsAsync([
            ShopTag.CreateWithId(ShopTagIds.Specialty, "specialty", "Specialty", null, 0)
        ]);
        await FluentActions.Awaiting(() => WriteOwner(shop, owner, tags.Object, [ShopTagIds.Specialty]))
            .Should().ThrowAsync<ValidationException>();
        shop.ProfileRevision.Should().Be(0);
        shop.ShopTags.Should().BeEmpty();
    }

    [Theory]
    [InlineData(DomainCoffeeShopStatus.PermanentlyClosed, DomainCoffeeShopStatus.Active)]
    [InlineData(DomainCoffeeShopStatus.Active, DomainCoffeeShopStatus.PermanentlyClosed)]
    public async Task Owner_CannotChangePermanentClosure(DomainCoffeeShopStatus current, DomainCoffeeShopStatus desired)
    {
        var shop = NewShop();
        shop.SetStatus(current);
        var owner = Guid.NewGuid();
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, owner, _ct)).ReturnsAsync(shop);
        await FluentActions.Awaiting(() => WriteOwner(shop, owner, Mock.Of<IQueryShopTagRepository>(), status: desired))
            .Should().ThrowAsync<ValidationException>();
        shop.Status.Should().Be(current);
        shop.ProfileRevision.Should().Be(0);
    }

    [Fact]
    public async Task Owner_UsesActiveCatalogForOfferingsAndNeverReplacesTagsOutsideItsScope()
    {
        var shop = NewShop();
        var owner = Guid.NewGuid();
        var inactive = Guid.NewGuid();
        var breakfast = ShopTag.Create("breakfasts", "Завтраки");
        var custom = ShopTag.Create("editor-choice", "Decaf");
        shop.SetTags([custom.Id, inactive, ShopTagIds.ToGo], Guid.NewGuid());
        var tags = new Mock<IQueryShopTagRepository>();
        tags.Setup(x => x.GetActiveAsync(_ct)).ReturnsAsync([
            breakfast, custom, ShopTag.CreateWithId(ShopTagIds.ToGo, "to_go", "Takeaway", null, 0)
        ]);
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, owner, _ct)).ReturnsAsync(shop);
        Guid[] scope = [ShopTagIds.ToGo, breakfast.Id];

        await FluentActions.Awaiting(() => WriteOwner(shop, owner, tags.Object, [custom.Id], scope: scope))
            .Should().ThrowAsync<ValidationException>();
        await FluentActions.Awaiting(() => WriteOwner(shop, owner, tags.Object, [inactive], scope: scope))
            .Should().ThrowAsync<ValidationException>();
        await WriteOwner(shop, owner, tags.Object, [breakfast.Id], scope: scope);
        shop.ShopTags.Single(t => t.TagId == breakfast.Id).AssignedByUserId.Should().Be(owner);
        shop.ShopTags.Select(t => t.TagId).Should().BeEquivalentTo(new[] { custom.Id, inactive, breakfast.Id });

        await WriteOwner(shop, owner, tags.Object, [], scope: scope);
        shop.ShopTags.Select(t => t.TagId).Should().BeEquivalentTo(new[] { custom.Id, inactive });
        shop.ProfileRevision.Should().Be(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Owner_StaleOrMissingScopeCannotRemoveNewlyFactualTag(bool missing)
    {
        var shop = NewShop();
        var owner = Guid.NewGuid();
        var milk = ShopTag.Create("plan-based-milk", "Растительное молоко");
        shop.SetTags([milk.Id], owner);
        var tags = new Mock<IQueryShopTagRepository>();
        tags.Setup(x => x.GetActiveAsync(_ct)).ReturnsAsync([milk]);
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, owner, _ct)).ReturnsAsync(shop);

        var error = await FluentActions.Awaiting(() => WriteOwner(shop, owner, tags.Object, [],
            ContractPriceRange.Expensive, scope: missing ? null : []))
            .Should().ThrowAsync<ConflictException>();
        error.Which.StatusCode.Should().Be(409);
        shop.ShopTags.Single().TagId.Should().Be(milk.Id);
        shop.PriceRange.Should().Be(DomainPriceRange.Cheap);
        shop.ProfileRevision.Should().Be(0);
    }

    private Task WriteOwner(DomainCoffeeShop shop, Guid owner, IQueryShopTagRepository tags,
        IReadOnlyList<Guid>? factualTagIds = null, ContractPriceRange? price = null,
        DomainCoffeeShopStatus? status = null, IReadOnlyList<Guid>? scope = null) =>
        UpdateOwnerCoffeeShopHandler.Handle(
            new UpdateOwnerCoffeeShopCommand(shop.Id, owner, shop.Name, null, null, null, null, null, null, null, null)
            { FactualTagIds = factualTagIds, FactualTagScopeIds = scope, PriceRange = price,
                Status = status, ExpectedRevision = shop.ProfileRevision },
            _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
            _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct, tags);

    [Fact]
    public async Task Admin_InvalidName_RejectsWholePatchBeforeSchedulesChange()
    {
        var shop = NewShop();
        _shops.Setup(x => x.GetByIdWithCatalogsAsync(shop.Id, _ct)).ReturnsAsync(shop);

        var action = () => UpdateAdminCoffeeShopHandler.Handle(
            new UpdateAdminCoffeeShopCommand(shop.Id, "   ", "Changed", ContractPriceRange.Expensive,
                DomainCoffeeShopStatus.TemporarilyClosed, null, null, [MondayClosed()], null),
            _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
            _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct);

        await action.Should().ThrowAsync<ValidationException>();
        shop.Name.Should().Be("Original");
        shop.Description.Should().BeNull();
        shop.PriceRange.Should().Be(DomainPriceRange.Cheap);
        shop.Status.Should().Be(DomainCoffeeShopStatus.Active);
        shop.Schedules.Should().BeEmpty();
        _unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Never);
    }

    [Theory]
    [InlineData(99, null)]
    [InlineData(1, 99)]
    public async Task Admin_InvalidEnum_RejectsWholePatch(int priceRange, int? status)
    {
        var shop = NewShop();
        _shops.Setup(x => x.GetByIdWithCatalogsAsync(shop.Id, _ct)).ReturnsAsync(shop);

        var action = () => UpdateAdminCoffeeShopHandler.Handle(
            new UpdateAdminCoffeeShopCommand(shop.Id, "Changed", null, (ContractPriceRange)priceRange,
                status is null ? null : (DomainCoffeeShopStatus)status, null, null, [MondayClosed()], null),
            _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
            _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct);

        await action.Should().ThrowAsync<ValidationException>();
        shop.Name.Should().Be("Original");
        shop.Schedules.Should().BeEmpty();
        _unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Never);
    }

    [Fact]
    public async Task Owner_InvalidDescription_RejectsWholePatchBeforeSchedulesChange()
    {
        var shop = NewShop();
        var ownerId = Guid.NewGuid();
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, ownerId, _ct)).ReturnsAsync(shop);

        var action = () => UpdateOwnerCoffeeShopHandler.Handle(
            new UpdateOwnerCoffeeShopCommand(shop.Id, ownerId, "Changed", new string('x', 501),
                null, null, null, null, null, [MondayClosed()], null),
            _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
            _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct, Mock.Of<IQueryShopTagRepository>());

        await action.Should().ThrowAsync<ValidationException>();
        shop.Name.Should().Be("Original");
        shop.Schedules.Should().BeEmpty();
        _unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Never);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleProfileRevision_RejectsBeforeMutation(bool owner)
    {
        var shop = NewShop();
        var ownerId = Guid.NewGuid();
        _shops.Setup(x => x.GetByIdWithCatalogsAsync(shop.Id, _ct)).ReturnsAsync(shop);
        _shops.Setup(x => x.GetByIdWithCatalogsForOwnerAsync(shop.Id, ownerId, _ct)).ReturnsAsync(shop);

        Func<Task> action = owner
            ? () => UpdateOwnerCoffeeShopHandler.Handle(
                new UpdateOwnerCoffeeShopCommand(shop.Id, ownerId, "Changed", null,
                    null, null, null, null, null, [MondayClosed()], null)
                { ExpectedRevision = 1 },
                _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
                _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct, Mock.Of<IQueryShopTagRepository>())
            : () => UpdateAdminCoffeeShopHandler.Handle(
                new UpdateAdminCoffeeShopCommand(shop.Id, "Changed", null, ContractPriceRange.Expensive,
                    null, null, null, [MondayClosed()], null)
                { ExpectedRevision = 1 },
                _shops.Object, _cities.Object, _equipment.Object, _beans.Object, _roasters.Object, _brew.Object,
                _bus.Object, _media, Mock.Of<IAddressGeocoder>(), _ct);

        await action.Should().ThrowAsync<ConflictException>();
        shop.Name.Should().Be("Original");
        shop.Schedules.Should().BeEmpty();
        _bus.Verify(b => b.PublishAsync(It.IsAny<ShopProfileCacheInvalidationRequested>()), Times.Never);
    }

    [Fact]
    public async Task Focus_InvalidEnum_ReturnsBadRequestWithoutMutation()
    {
        var shop = NewShop();
        shop.SetCoffeeFocus(CoffeeFocusType.Specialty);
        _shops.Setup(x => x.GetByIdAsync(shop.Id, _ct)).ReturnsAsync(shop);

        var response = await SetAdminCoffeeShopFocusHandler.Handle(
            new SetAdminCoffeeShopFocusCommand(shop.Id, (CoffeeShopType)99, Guid.NewGuid()),
            _shops.Object, _bus.Object, _media, _ct);

        response.StatusCode.Should().Be((int)HttpStatusCode.BadRequest);
        shop.Type.Should().Be(CoffeeFocusType.Specialty);
        _unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Never);
        _bus.Verify(x => x.PublishAsync(It.IsAny<ShopProfileCacheInvalidationRequested>()), Times.Never);
    }

    private static DomainCoffeeShop NewShop() => new(null, "Original", null, DomainPriceRange.Cheap, Guid.NewGuid());

    private static ScheduleDto MondayClosed() => new(DayOfWeek.Monday, true, []);
}
