using CoffeePeek.Contract.Dtos.PublicAddresses;
using CoffeePeek.Moderation.Application.Abstractions;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Contract.Dtos;
using CoffeePeek.Contract.Dtos.CoffeeShop;
using CoffeePeek.Contract.Dtos.Menu;
using CoffeePeek.Contract.Enums;
using CoffeePeek.Moderation.Application.Features.ShopChangeRequests;
using CoffeePeek.Shared.Kernel.Options;
using CoffeePeek.Shared.Kernel.Response;
using CoffeePeek.Shared.Auth;
using CoffeePeek.Moderation.Application.Services;
using CoffeePeek.ModerationService.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Reflection;
using System.Security.Claims;
using Wolverine;

namespace CoffeePeek.ModerationService.Tests;

public class ShopChangeRequestPhotoUrlsTests
{
    private static readonly MediaPublicUrlOptions Options = new()
    {
        PublicEndpoint = "https://media.example.test/",
        ShopBucketName = "coffeepeek.shops"
    };

    [Fact]
    public void Enrich_GalleryPhotosHavePreviewUrlsBeforeApproval()
    {
        var retainedId = Guid.NewGuid();
        var photos = Enumerable.Range(1, 5)
            .Select(i => new UploadedPhotoDto($"photo-{i}.jpg", "image/jpeg", $"shops/photo-{i}.jpg", 42))
            .ToArray();
        var request = Request(ShopChangeSection.Photos, new(Photos: new([retainedId], photos)));

        var result = ShopChangeRequestPhotoUrls.Enrich(request, Options);

        result.Status.Should().Be(ModerationStatus.Pending);
        result.Payload.Photos!.RetainedPhotoIds.Should().Equal(retainedId);
        result.Payload.Photos.NewPhotos.Should().HaveCount(5);
        for (var i = 0; i < photos.Length; i++)
        {
            result.Payload.Photos.NewPhotos[i].Should().BeEquivalentTo(photos[i], x => x.Excluding(p => p.FullUrl));
            result.Payload.Photos.NewPhotos[i].FullUrl.Should().Be($"https://media.example.test/coffeepeek.shops/{photos[i].StorageKey}");
        }
        request.Payload.Photos!.NewPhotos.Should().OnlyContain(photo => photo.FullUrl == null);
    }

    [Fact]
    public void Enrich_MenuPhotosPreserveMenuItemsAndRetainedSelections()
    {
        var item = new UpdateShopMenuItemRequest("espresso", MenuItemAvailability.Present, 5);
        var retainedId = Guid.NewGuid();
        var photo = new UploadedPhotoDto("menu.jpg", "image/jpeg", "menus/menu.jpg", 84);
        var request = Request(ShopChangeSection.Menu, new(Menu: new([item], [retainedId], [photo])));

        var result = ShopChangeRequestPhotoUrls.Enrich(request, Options);

        result.Payload.Menu!.Items.Should().Equal(item);
        result.Payload.Menu.RetainedPhotoIds.Should().Equal(retainedId);
        result.Payload.Menu.NewPhotos.Single().FullUrl.Should().Be("https://media.example.test/coffeepeek.shops/menus/menu.jpg");
        request.Payload.Menu!.NewPhotos.Single().FullUrl.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Enrich_WithoutConfiguredEndpointDoesNotUseClientSuppliedUrl(string endpoint)
    {
        var photo = new UploadedPhotoDto("photo.jpg", "image/jpeg", "shops/photo.jpg", 42, "https://untrusted.example.test/photo.jpg");
        var request = Request(ShopChangeSection.Photos, new(Photos: new([], [photo])));

        var result = ShopChangeRequestPhotoUrls.Enrich(request, new() { PublicEndpoint = endpoint });

        result.Payload.Photos!.NewPhotos.Single().FullUrl.Should().BeNull();
    }

    [Fact]
    public void Enrich_ReplacesClientSuppliedUrlWithConfiguredStorageUrl()
    {
        var photo = new UploadedPhotoDto("photo.jpg", "image/jpeg", "shops/photo.jpg", 42, "https://untrusted.example.test/photo.jpg");
        var request = Request(ShopChangeSection.Photos, new(Photos: new([], [photo])));

        var result = ShopChangeRequestPhotoUrls.Enrich(request, Options);

        result.Payload.Photos!.NewPhotos.Single().FullUrl.Should().Be("https://media.example.test/coffeepeek.shops/shops/photo.jpg");
    }

    [Fact]
    public void Enrich_NonPhotoChangesPreserveAllRequestFields()
    {
        var request = Request(ShopChangeSection.Description, new(Description: "Updated description"));

        var result = ShopChangeRequestPhotoUrls.Enrich(request, Options);

        result.Should().BeEquivalentTo(request);
    }

    [Fact]
    public async Task GetById_ModeratorResponseIncludesPendingPhotoPreview()
    {
        var request = Request(ShopChangeSection.Photos,
            new(Photos: new([], [new("photo.jpg", "image/jpeg", "shops/photo.jpg", 42)])));
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request));

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Payload.Photos!.NewPhotos.Single().FullUrl.Should().Be("https://media.example.test/coffeepeek.shops/shops/photo.jpg");
        request.Payload.Photos!.NewPhotos.Single().FullUrl.Should().BeNull();
    }

    [Fact]
    public async Task GetAll_EnrichesPreviewWithoutChangingPagination()
    {
        var request = Request(ShopChangeSection.Menu,
            new(Menu: new([], [], [new("menu.jpg", "image/jpeg", "menus/menu.jpg", 42)])));
        var page = new ShopChangeRequestPageDto([request], 4, 4, 2, 1);
        var controller = Controller(Response<ShopChangeRequestPageDto>.Success(page));

        var result = await controller.GetAll(new(), TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestPageDto>>().Subject;
        response.Data.TotalItems.Should().Be(4);
        response.Data.CurrentPage.Should().Be(2);
        response.Data.PageSize.Should().Be(1);
        response.Data.Items.Single().Payload.Menu!.NewPhotos.Single().FullUrl.Should().Be("https://media.example.test/coffeepeek.shops/menus/menu.jpg");
        controller.Response.Headers["X-Total-Count"].ToString().Should().Be("4");
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Moderator")]
    public async Task GetById_MyModeratedEditIncludesCanonicalShopAndPreservesInternalFields(string role)
    {
        var request = Request(ShopChangeSection.Photos, new(Photos: new([], [])));
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId,
            new ShopLookup(request.ShopId), role);

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Should().BeEquivalentTo(request with { Shop = new("test-shop", "/shops/test-shop", 3) });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetById_MissingOrUnavailableAddressStillReturnsOwnModeratorDetail(bool unavailable)
    {
        var request = Request(ShopChangeSection.Description, new(Description: "Updated"));
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId,
            new ShopLookup(Guid.NewGuid(), unavailable));

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Should().BeEquivalentTo(request);
    }

    [Fact]
    public async Task GetById_RegularAuthorStillGetsOnlyThePublicContract()
    {
        var request = Request(ShopChangeSection.Description, new(Description: "Updated"));
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId,
            new ShopLookup(request.ShopId), "User");

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<PublicShopChangeRequestDto>>().Subject;
        response.Data.Shop!.Slug.Should().Be("test-shop");
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Moderator")]
    public async Task GetById_MyModeratedRoastersEditIncludesPublicSlugsAndPreservesIds(string role)
    {
        var roasters = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var request = Request(ShopChangeSection.Roasters, new(RoasterIds: roasters));
        var lookup = new MultiKindLookup(request.ShopId, new()
        {
            ["roasters"] = new()
            {
                [roasters[0]] = new(roasters[0], "roaster-one", "/roasters/roaster-one", 1),
                [roasters[1]] = new(roasters[1], "roaster-two", "/roasters/roaster-two", 1),
                [roasters[2]] = new(roasters[2], "roaster-three", "/roasters/roaster-three", 1)
            }
        });
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId, lookup, role);

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Shop.Should().Be(new PublicAddressDto("test-shop", "/shops/test-shop", 3));
        response.Data.Payload.RoasterIds.Should().Equal(roasters);
        response.Data.Payload.Roasters.Should().Equal("roaster-one", "roaster-two", "roaster-three");
        response.Data.Payload.Tags.Should().BeNull();
        response.Data.Payload.Equipments.Should().BeNull();
        response.Data.Payload.BrewMethods.Should().BeNull();
    }

    [Fact]
    public async Task GetById_MyModeratedEmptySelectionReturnsEmptySlugArrayWithoutLookup()
    {
        var request = Request(ShopChangeSection.Roasters, new(RoasterIds: []));
        var lookup = new MultiKindLookup(request.ShopId, new());
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId, lookup, "Admin");

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Payload.Roasters.Should().NotBeNull().And.BeEmpty();
        lookup.RequestedKinds.Should().Equal("shops");
    }

    [Fact]
    public async Task GetById_MyModeratedRoastersEditSurvivesUnavailableLookup()
    {
        var roasters = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var request = Request(ShopChangeSection.Roasters, new(RoasterIds: roasters));
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), request.SubmittedByUserId,
            new ShopLookup(request.ShopId, unavailable: true), "Moderator");

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Payload.RoasterIds.Should().Equal(roasters);
        response.Data.Payload.Roasters.Should().BeNull();
        response.Data.Shop.Should().BeNull();
    }

    [Fact]
    public async Task GetById_OtherAuthorsRoastersEditDoesNotEnrichPublicSlugs()
    {
        var roasters = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var request = Request(ShopChangeSection.Roasters, new(RoasterIds: roasters));
        var lookup = new MultiKindLookup(request.ShopId, new());
        var controller = Controller(Response<ShopChangeRequestDto>.Success(request), Guid.NewGuid(), lookup, "Admin");

        var result = await controller.GetById(request.Id, TestContext.Current.CancellationToken);

        var response = ((OkObjectResult)result).Value.Should().BeOfType<Response<ShopChangeRequestDto>>().Subject;
        response.Data.Payload.RoasterIds.Should().Equal(roasters);
        response.Data.Payload.Roasters.Should().BeNull();
        lookup.RequestedKinds.Should().BeEmpty();
    }

    [Fact]
    public void Serialize_StripsPublicSlugEnrichmentFields()
    {
        var roasterId = Guid.NewGuid();
        var json = ShopChangeRequestPayload.Serialize(ShopChangeSection.Roasters,
            new ShopChangePayloadDto(RoasterIds: [roasterId]) { Roasters = ["roaster-one"] });

        json.Should().Contain(roasterId.ToString());
        json.Should().NotContain("\"roasters\"");
    }

    private sealed class MultiKindLookup(Guid shopId, Dictionary<string, Dictionary<Guid, PublicAddressMetadata>> byKind)
        : IPublicAddressLookup
    {
        public List<string> RequestedKinds { get; } = [];

        public Task<PublicAddressMetadata[]> GetByIdsAsync(string kind, Guid[] ids, CancellationToken ct)
        {
            RequestedKinds.Add(kind);
            if (kind == "shops" && ids.SequenceEqual([shopId]))
                return Task.FromResult<PublicAddressMetadata[]>([new(shopId, "test-shop", "/shops/test-shop", 3)]);
            if (!byKind.TryGetValue(kind, out var map))
                return Task.FromResult(Array.Empty<PublicAddressMetadata>());
            return Task.FromResult(ids.Where(map.ContainsKey).Select(id => map[id]).ToArray());
        }

        public Task<PublicAddressMetadata?> ResolveAsync(string kind, string slug, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Guid[]> ResolveIdsAsync(string kind, string[] slugs, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class ShopLookup(Guid shopId, bool unavailable = false) : IPublicAddressLookup
    {
        public Task<PublicAddressMetadata[]> GetByIdsAsync(string kind, Guid[] ids, CancellationToken ct)
        {
            if (unavailable) throw new ServiceUnavailableException("Test unavailable");
            return Task.FromResult<PublicAddressMetadata[]>(kind == "shops" && ids.SequenceEqual([shopId])
                ? [new(shopId, "test-shop", "/shops/test-shop", 3)] : []);
        }

        public Task<PublicAddressMetadata?> ResolveAsync(string kind, string slug, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Guid[]> ResolveIdsAsync(string kind, string[] slugs, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private static ShopChangeRequestsController Controller(object response, Guid? actorId = null,
        IPublicAddressLookup? addresses = null, string role = "Admin")
    {
        var bus = DispatchProxy.Create<IMessageBus, ResponseBus>();
        ((ResponseBus)bus).Response = response;
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, (actorId ?? Guid.NewGuid()).ToString()),
                new Claim(ClaimTypes.Role, role)
            ], "test"))
        };
        return new(bus, new HeaderUserContext(new HttpContextAccessor { HttpContext = context }),
            new PublicModerationService(addresses!), Microsoft.Extensions.Options.Options.Create(Options))
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    public class ResponseBus : DispatchProxy
    {
        public object Response { get; set; } = null!;

        protected override object Invoke(MethodInfo? targetMethod, object?[]? args) => Response switch
        {
            Response<ShopChangeRequestDto> request => Task.FromResult(request),
            Response<ShopChangeRequestPageDto> page => Task.FromResult(page),
            _ => throw new NotSupportedException()
        };
    }

    private static ShopChangeRequestDto Request(ShopChangeSection section, ShopChangePayloadDto payload) => new(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), section, payload, ModerationStatus.Pending,
        null, null, null, DateTime.UtcNow, null);
}
