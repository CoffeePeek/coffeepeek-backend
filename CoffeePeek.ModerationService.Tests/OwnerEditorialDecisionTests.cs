using System.Reflection;
using System.Security.Claims;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Moderation.Application.Services;
using CoffeePeek.ModerationService.Controllers;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace CoffeePeek.ModerationService.Tests;

public class OwnerEditorialDecisionTests
{
    [Theory]
    [InlineData(404)]
    [InlineData(409)]
    public async Task StaleOrTransferredProposal_IsNotApproved(int status)
    {
        var moderator = Guid.NewGuid();
        var proposal = new ShopChangeRequestDto(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            ShopChangeSection.OwnerEditorial, new(OwnerEditorial: new(new(null, []), new(3, []))),
            ModerationStatus.Pending, null, null, null, DateTime.UtcNow, null);
        var bus = DispatchProxy.Create<IMessageBus, LookupOnlyBus>();
        ((LookupOnlyBus)bus).Proposal = proposal;
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, moderator.ToString())
            ], "test"))
        };
        var controller = new ShopChangeRequestsController(bus,
            new HeaderUserContext(new HttpContextAccessor { HttpContext = context }), new PublicModerationService(null!),
            Microsoft.Extensions.Options.Options.Create(new MediaPublicUrlOptions()))
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var response = await controller.Decide(proposal.Id, new(ModerationStatus.Approved, null),
            new Preflight(status), TestContext.Current.CancellationToken);

        Assert.IsType<ConflictObjectResult>(response);
        Assert.Equal(ModerationStatus.Pending, proposal.Status);
    }

    private sealed class Preflight(int status) : IOwnerEditorialShopPreflight
    {
        public Task<int> ValidateAsync(Guid shopId, Guid ownerId, OwnerEditorialShopChange change, CancellationToken ct)
            => Task.FromResult(status);
    }

    public class LookupOnlyBus : DispatchProxy
    {
        public ShopChangeRequestDto Proposal { get; set; } = null!;

        protected override object Invoke(MethodInfo? targetMethod, object?[]? args) =>
            args is [GetShopChangeRequestQuery, ..]
                ? Task.FromResult(Response<ShopChangeRequestDto>.Success(Proposal))
                : throw new InvalidOperationException("Stale proposal reached a mutation command.");
    }
}
