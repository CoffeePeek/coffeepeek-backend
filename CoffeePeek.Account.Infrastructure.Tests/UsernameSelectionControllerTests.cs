using System.Text.Json;
using CoffeePeek.Account.Application.Common.Interfaces;
using CoffeePeek.Account.Application.Common.Options;
using CoffeePeek.Account.Application.Features.User.SelectUsername;
using CoffeePeek.AccountService.Controllers;
using CoffeePeek.AccountService.Controllers.Contracts;
using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using Wolverine;

namespace CoffeePeek.Account.Infrastructure.Tests;

public sealed class UsernameSelectionControllerTests
{
    [Fact]
    public async Task EndpointUsesAuthenticatedOwnerAndExplicitWireContract()
    {
        var owner = Guid.NewGuid();
        var bus = new Mock<IMessageBus>(MockBehavior.Strict);
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetUserIdOrThrow()).Returns(owner);
        var ct = TestContext.Current.CancellationToken;
        bus.Setup(b => b.InvokeAsync<UpdateEntityResponse<string>>(
                It.Is<object>(c => c is SelectUsernameCommand && ((SelectUsernameCommand)c).UserId == owner
                    && ((SelectUsernameCommand)c).Username == "Chosen"), ct, null))
            .ReturnsAsync(UpdateEntityResponse<string>.Success("Chosen"));
        var request = JsonSerializer.Deserialize<UsernameSelectionRequest>(
            "{\"username\":\"Chosen\",\"userId\":\"00000000-0000-0000-0000-000000000001\",\"freeRename\":true}",
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var controller = new UsernameSelectionController(bus.Object, user.Object);
        var result = Assert.IsType<OkObjectResult>(await controller.Select(request,
            Mock.Of<IProfileAddressService>(), Microsoft.Extensions.Options.Options.Create(new PublicAddressOptions()), ct));
        var body = Assert.IsType<Response<PublicUsernameSelectionResponse>>(result.Value);
        var json = JsonSerializer.SerializeToElement(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("Chosen", json.GetProperty("data").GetProperty("username").GetString());
        Assert.False(json.GetProperty("data").GetProperty("usernameSelectionRequired").GetBoolean());
        Assert.NotEmpty(typeof(UsernameSelectionController).GetCustomAttributes(typeof(AuthorizeAttribute), true));
        bus.VerifyAll();
    }
}
