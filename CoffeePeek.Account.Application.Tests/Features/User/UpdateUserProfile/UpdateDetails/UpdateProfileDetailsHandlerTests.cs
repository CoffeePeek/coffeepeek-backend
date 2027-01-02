using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CoffeePeek.Account.Application.Features.User.GetProfile;
using CoffeePeek.Account.Application.Features.User.UpdateUserProfile.UpdateDetails;
using CoffeePeek.Account.Application.Mapper;
using CoffeePeek.Account.Domain.Entities.RoleAggregate;
using CoffeePeek.Account.Domain.Entities.UserAggregate;
using CoffeePeek.Shared.Kernel;
using CoffeePeek.Shared.Kernel.Exceptions;
using CoffeePeek.Shared.Kernel.Options;
using FluentAssertions;
using Moq;
using Xunit;

namespace CoffeePeek.Account.Application.Tests.Features.User.UpdateUserProfile.UpdateDetails;

public class UpdateProfileDetailsHandlerTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();

    [Fact]
    public async Task Handle_SavesAndReturnsTheWholeResultWithoutRewritingTheUser()
    {
        var user = NewUser();
        user.UpdateDetails("Минск", "insta", null, null);
        _users.Setup(r => r.GetById(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        var result = await Handle(new(user.Id, Instagram: "", Telegram: "@peek"));

        result.Data.Should().Be(new ProfileDetailsResponse("Минск", null, null, "peek"));
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _users.Verify(r => r.Update(It.IsAny<DomainUser>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InvalidValueOrUnknownUser_SavesNothing()
    {
        var user = NewUser();
        _users.Setup(r => r.GetById(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        await FluentActions.Awaiting(() => Handle(new(user.Id, Threads: "https://threads.com/x"))).Should().ThrowAsync<ValidationException>();
        await FluentActions.Awaiting(() => Handle(new(Guid.NewGuid(), City: "Минск"))).Should().ThrowAsync<NotFoundException>();

        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Request_ReadsClientNamesAndIgnoresAnotherUserId()
    {
        var command = JsonSerializer.Deserialize<UpdateProfileDetailsCommand>(
            $$"""{"city":"Минск","telegram":"","instagram":null,"userId":"{{Guid.NewGuid()}}"}""", Web);

        command.Should().Be(new UpdateProfileDetailsCommand(Guid.Empty, "Минск", Telegram: ""));
    }

    [Fact]
    public void PublicProfile_UsesTheNamesTheClientReads()
    {
        var user = NewUser();
        user.UpdateDetails("Минск", "insta", "thr", "tele");
        var mapper = MapsterConfiguration.CreateMapper(new MediaPublicUrlOptions { PublicEndpoint = "https://media.example" });

        var profile = JsonSerializer.SerializeToElement(
            mapper.Map<PublicUserProfileResponse>(user) with { WantToTryCount = 7, LeaderboardRank = 3 }, Web);
        var own = JsonSerializer.SerializeToElement(mapper.Map<UserProfileResponse>(user), Web);

        foreach (var body in new[] { profile, own })
        {
            body.GetProperty("city").GetString().Should().Be("Минск");
            body.GetProperty("instagram").GetString().Should().Be("insta");
            body.GetProperty("threads").GetString().Should().Be("thr");
            body.GetProperty("telegram").GetString().Should().Be("tele");
        }
        profile.GetProperty("wantToTryCount").GetInt32().Should().Be(7);
        profile.GetProperty("leaderboardRank").GetInt32().Should().Be(3);
    }

    private static DomainUser NewUser() => DomainUser.Register("user@example.com", "testuser", "hash", Role.Create("User"));

    private Task<Shared.Kernel.Response.UpdateEntityResponse<ProfileDetailsResponse>> Handle(UpdateProfileDetailsCommand command) =>
        UpdateProfileDetailsHandler.Handle(command, _users.Object, _unitOfWork.Object, CancellationToken.None);
}
