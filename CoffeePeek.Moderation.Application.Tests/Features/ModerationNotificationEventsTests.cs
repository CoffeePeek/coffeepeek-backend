using CoffeePeek.Contract.Catalog;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using Section = CoffeePeek.Contract.Enums.ShopChangeSection;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.ShopIssueReports.CreateShopIssueReport;
using CoffeePeek.Moderation.Domain.Aggregates.ShopChangeRequestAggregate;
using CoffeePeek.Moderation.Domain.Aggregates.ShopIssueReportAggregate;
using CoffeePeek.Shared.Kernel;
using FluentAssertions;
using Moq;

namespace CoffeePeek.Moderation.Application.Tests.Features;

public class ModerationNotificationEventsTests
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task ShopChange_CreatesNotificationForSavedRequest()
    {
        var repository = new Mock<IShopChangeRequestRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var command = new CreateShopChangeRequestCommand(shopId, CoffeePeek.Contract.Enums.ShopChangeSection.Description,
            new ShopChangePayloadDto(Description: "Updated")) { UserId = userId };

        var (response, notification) = await CreateShopChangeRequestHandler.Handle(command,
            repository.Object, unitOfWork.Object, Mock.Of<IMenuDrinkCatalog>(), _ct);

        response.IsSuccess.Should().BeTrue();
        notification.Should().Be(new ModerationSubmissionCreated(ModerationSubmissionKind.ShopChange,
            response.Data!.Id, userId, "Description", shopId, "Обновить описание"));
        unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Once);
    }

    [Theory]
    [InlineData(Section.Menu, "В наличии по заявке: 3 · Нет в наличии: 1 · Латте 6 BYN · Капучино 5,5 BYN")]
    [InlineData(Section.Roasters, "Обжарщиков в предложенном списке: 2")]
    [InlineData(Section.OwnerEditorial, "Волна: 2 → 3 · Теги: +1, −1")]
    [InlineData(Section.Contacts, "Заполнено контактов: 1")]
    public async Task ShopChange_OnlySummarizesValidatedProposal(Section section, string summary)
    {
        var payload = section switch
        {
            Section.Menu => new ShopChangePayloadDto(Menu: new ShopChangeMenuDto(
                [new UpdateShopMenuItemRequest("latte", MenuItemAvailability.Present, 6m),
                 new UpdateShopMenuItemRequest("espresso", MenuItemAvailability.Absent, null),
                 new UpdateShopMenuItemRequest("cappuccino", MenuItemAvailability.Present, 5.50m),
                 new UpdateShopMenuItemRequest("americano", MenuItemAvailability.Present, 5m)], [], [], 1)),
            Section.OwnerEditorial => new ShopChangePayloadDto(OwnerEditorial:
                new OwnerEditorialShopChange(new(2, [Guid.NewGuid()]), new(3, [Guid.NewGuid()]))),
            Section.Roasters => new ShopChangePayloadDto(RoasterIds: [Guid.NewGuid(), Guid.NewGuid()]),
            _ => new ShopChangePayloadDto(Contacts: new ShopChangeContactsDto(null, "private@example.test", null, null))
        };
        var drinks = new Mock<IMenuDrinkCatalog>();
        drinks.Setup(d => d.GetActiveAsync(_ct)).ReturnsAsync(StandardCoffeeDrinks.All);
        var command = new CreateShopChangeRequestCommand(Guid.NewGuid(), section, payload) { UserId = Guid.NewGuid() };

        var (response, notification) = await CreateShopChangeRequestHandler.Handle(command,
            Mock.Of<IShopChangeRequestRepository>(), Mock.Of<IUnitOfWork>(), drinks.Object, _ct);

        response.IsSuccess.Should().BeTrue();
        notification!.Details.Should().Be(summary);
    }

    [Fact]
    public async Task ShopIssue_CreatesNotificationForSavedReport()
    {
        var repository = new Mock<IShopIssueReportRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var shopId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var command = new CreateShopIssueReportCommand(shopId, ShopIssueCategory.IncorrectAddress,
            "The location is wrong") { UserId = userId };

        var (response, notification) = await CreateShopIssueReportHandler.Handle(command,
            repository.Object, unitOfWork.Object, _ct);

        response.IsSuccess.Should().BeTrue();
        notification.Kind.Should().Be(ModerationSubmissionKind.ShopIssue);
        notification.UserId.Should().Be(userId);
        notification.RelatedId.Should().Be(shopId);
        notification.Details.Should().Be(command.Description);
        unitOfWork.Verify(x => x.SaveChangesAsync(_ct), Times.Once);
    }
}
