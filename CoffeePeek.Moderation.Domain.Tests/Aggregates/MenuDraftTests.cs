using CoffeePeek.Moderation.Domain.Aggregates.MenuDraftAggregate;
using CoffeePeek.Shared.Kernel.Exceptions;
using FluentAssertions;

namespace CoffeePeek.Moderation.Domain.Tests.Aggregates;

public class MenuDraftTests
{
    private static MenuDraft Pending()
    {
        var menu = MenuDraft.CreateEmpty();
        menu.AttachPhotos([("menu.jpg", "image/jpeg", "menus/one", 100)], DateTime.UtcNow);
        return menu;
    }

    [Fact]
    public void ParseResult_AfterManualEdit_DoesNotOverwriteIt()
    {
        var menu = Pending();
        var requestId = menu.ParseRequestId;
        menu.ApplyManualItems([new() { Slug = "latte", Availability = 1, Price = 7 }], DateTime.UtcNow);

        menu.ApplyParseResult(true, null, null, [], [], DateTime.UtcNow, requestId).Should().BeFalse();
        menu.Items.Should().ContainSingle().Which.Price.Should().Be(7);
        menu.ParseStatus.Should().Be((int)MenuDraftParseStatus.Ready);
    }

    [Fact]
    public void ParseResult_OnlyCurrentRequestIsAcceptedOnce()
    {
        var menu = Pending();
        var previous = menu.ParseRequestId;
        menu.MarkParsePending();
        var current = menu.ParseRequestId;

        menu.ApplyParseResult(true, null, null, [], [], DateTime.UtcNow, previous).Should().BeFalse();
        menu.ApplyParseResult(true, null, null, [], [], DateTime.UtcNow, current).Should().BeTrue();
        menu.ApplyParseResult(false, "old error", null, [], [], DateTime.UtcNow, current).Should().BeFalse();
        menu.ParseStatus.Should().Be((int)MenuDraftParseStatus.Ready);
    }

    [Fact]
    public void AttachingTheSamePhotos_KeepsTheRunningAndTheFinishedParse()
    {
        (string, string, string, long) one = ("menu.jpg", "image/jpeg", "menus/one", 100), two = ("back.png", "image/png", "menus/two", 200);
        var menu = Pending();
        var first = menu.ParseRequestId;
        menu.AttachPhotos([one, one], DateTime.UtcNow).Should().BeFalse();
        (menu.ParseRequestId == first).Should().BeTrue();
        menu.ApplyParseResult(true, null, null, [], [], DateTime.UtcNow, first).Should().BeTrue();

        menu.AttachPhotos([one], DateTime.UtcNow).Should().BeFalse();
        menu.ParseStatus.Should().Be((int)MenuDraftParseStatus.Ready);

        menu.AttachPhotos([one, two], DateTime.UtcNow).Should().BeTrue();
        menu.Photos.Should().HaveCount(2);
        menu.ParseStatus.Should().Be((int)MenuDraftParseStatus.Pending);
        var second = menu.ParseRequestId;
        (second == first).Should().BeFalse();

        menu.MarkParsePending();
        (menu.ParseRequestId == second).Should().BeFalse();
    }

    [Fact]
    public void UpdatedDate_MovesForContentButNotForParseRequestOrFailure()
    {
        var attached = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var menu = MenuDraft.CreateEmpty();
        menu.AttachPhotos([("menu.jpg", "image/jpeg", "menus/one", 100)], attached);

        menu.ApplyParseResult(false, "failed", null, [], [], attached.AddDays(1), menu.ParseRequestId).Should().BeTrue();
        menu.MarkParsePending();
        menu.UpdatedAtUtc.Should().Be(attached);

        menu.ApplyParseResult(true, null, null, [], [], attached.AddDays(2), menu.ParseRequestId).Should().BeTrue();
        menu.UpdatedAtUtc.Should().Be(attached);

        menu.MarkParsePending();
        menu.ApplyParseResult(true, null, null, [new() { Slug = "latte", Availability = 1, Price = 7 }], [],
            attached.AddDays(3), menu.ParseRequestId).Should().BeTrue();
        menu.UpdatedAtUtc.Should().Be(attached.AddDays(3));
    }

    [Fact]
    public void UpdatedDate_StaysWhenSameContentIsSavedAgain()
    {
        var saved = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var menu = MenuDraft.CreateEmpty();
        menu.AttachPhotos([("menu.jpg", "image/jpeg", "menus/one", 100)], saved);
        menu.ApplyManualItems([new() { Slug = "latte", Availability = 1, Price = 7 }], saved);

        menu.AttachPhotos([("menu.jpg", "image/jpeg", "menus/one", 100)], saved.AddDays(1));
        menu.MarkParsePending();
        menu.ApplyParseResult(true, null, null, [new() { Slug = "latte", Availability = 1, Price = 9 }], [],
            saved.AddDays(2), menu.ParseRequestId).Should().BeTrue();
        menu.ApplyManualItems([new() { Slug = " LATTE ", Availability = 1, Price = 7 }], saved.AddDays(3));
        menu.ApplyManualItems([], saved.AddDays(4));
        menu.UpdatedAtUtc.Should().Be(saved);

        menu.ApplyManualItems([new() { Slug = "latte", Availability = 1, Price = 8 }], saved.AddDays(5));
        menu.UpdatedAtUtc.Should().Be(saved.AddDays(5));
    }

    [Fact]
    public void ManualEdit_AbsentItemWithPrice_IsRejected()
    {
        var menu = MenuDraft.CreateEmpty();
        Action edit = () => menu.ApplyManualItems([new() { Slug = "latte", Availability = 2, Price = 7 }], DateTime.UtcNow);
        edit.Should().Throw<DomainException>();
        menu.Items.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(7, 99)]
    public void InvalidManualEdit_IsAtomic(int price, int availability)
    {
        var menu = Pending();
        var requestId = menu.ParseRequestId;
        Action edit = () => menu.ApplyManualItems(
            [new() { Slug = "latte", Availability = 1 }, new() { Slug = "espresso", Availability = availability, Price = price }],
            DateTime.UtcNow);

        edit.Should().Throw<DomainException>();
        menu.Items.Should().BeEmpty();
        menu.ParseRequestId.Should().Be(requestId);
    }

    [Fact]
    public void Reparse_PreservesPricesPreviouslyEnteredManually()
    {
        var menu = Pending();
        menu.ApplyManualItems([new() { Slug = "latte", Availability = 1, Price = 9 }], DateTime.UtcNow);
        menu.MarkParsePending();

        menu.ApplyParseResult(true, null, null,
            [new() { Slug = "latte", Availability = 1, Price = 7 }], [], DateTime.UtcNow, menu.ParseRequestId)
            .Should().BeTrue();

        menu.Items.Should().ContainSingle().Which.Price.Should().Be(9);
    }

    [Fact]
    public void ManualEdit_NormalizesSlugBeforeMatchingExistingItem()
    {
        var menu = MenuDraft.CreateEmpty();
        menu.ApplyManualItems([new() { Slug = "latte", Availability = 1, Price = 7 }], DateTime.UtcNow);

        menu.ApplyManualItems([new() { Slug = " LATTE ", Availability = 1, Price = 9 }], DateTime.UtcNow);

        menu.Items.Should().ContainSingle().Which.Price.Should().Be(9);
    }

    [Fact]
    public void TooManyPhotos_RejectsWholeBatch()
    {
        var menu = Pending();
        Action attach = () => menu.AttachPhotos(Enumerable.Range(0, 4)
            .Select(i => ("menu.jpg", "image/jpeg", $"menus/{i}", 100L)).ToArray(), DateTime.UtcNow);

        attach.Should().Throw<DomainException>();
        menu.Photos.Should().ContainSingle();
    }
}
