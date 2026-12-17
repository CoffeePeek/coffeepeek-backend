using CoffeePeek.Contract.Events.Moderation;
using CoffeePeek.Moderation.Domain.Aggregates.ModerationReviewAggregate;
using CoffeePeek.Moderation.Domain.Common.Enums;

namespace CoffeePeek.Moderation.Infrastructure.Notifications;

internal static class TelegramModerationCard
{
    internal static object Create(ModerationSubmissionCreated submission, ModerationReview? review,
        string? shopName, TelegramModerationOptions settings)
    {
        var id = submission.SubmissionId;
        var (title, path, query, button) = submission.Kind switch
        {
            ModerationSubmissionKind.Shop =>
                ("Новая кофейня", $"/shops/{id:D}", $"shop={id:D}", "Открыть заявку"),
            ModerationSubmissionKind.Roaster =>
                ("Новый обжарщик", $"/roasters/{id:D}", $"roaster={id:D}", "Открыть заявку"),
            ModerationSubmissionKind.ShopChange =>
                ("Изменение кофейни", $"/shop-change-requests/{id:D}", $"request={id:D}", "Открыть заявку"),
            ModerationSubmissionKind.ShopIssue =>
                ("Жалоба на кофейню", "/shop-reports", "queue=shop-reports", "Открыть жалобы"),
            ModerationSubmissionKind.CheckIn =>
                ("Чек-ин", "/check-ins", "queue=check-ins", "Открыть чекины"),
            ModerationSubmissionKind.CheckInReport =>
                ("Жалоба на чек-ин", "/check-in-reports", "queue=check-in-reports", "Открыть жалобы"),
            _ => throw new ArgumentOutOfRangeException(nameof(submission))
        };

        var rows = new List<object[]>();
        if (settings.IsPrivateChat && settings.ModeratorUserId != Guid.Empty &&
            review is { ModerationStatus: ModerationStatus.Pending })
        {
            rows.Add([new { text = "✅ Одобрить", callback_data = $"a:{review.Id:N}" },
                new { text = "❌ Отклонить", callback_data = $"r:{review.Id:N}" }]);
        }
        var admin = settings.AdminBaseUrl.TrimEnd('/');
        object open = settings.IsPrivateChat && settings.MiniAppPath == "/telegram"
            ? new { text = button, web_app = new { url = $"{admin}{settings.MiniAppPath}?{query}" } }
            : new { text = button, url = $"{admin}{path}" };
        rows.Add([open]);

        return new
        {
            chat_id = settings.ChatId,
            text = settings.IsPrivateChat ? Format(title, submission, review, shopName) : title,
            link_preview_options = new { is_disabled = true },
            reply_markup = new { inline_keyboard = rows }
        };
    }

    private static string Format(string title, ModerationSubmissionCreated submission, ModerationReview? review,
        string? shopName)
    {
        var name = submission.Kind is ModerationSubmissionKind.Shop or ModerationSubmissionKind.Roaster
            ? submission.Subject : shopName;
        var lines = new List<string>
        {
            string.IsNullOrWhiteSpace(name) ? title : $"{title} · {OneLine(name, 100)}"
        };

        if (submission.Kind == ModerationSubmissionKind.ShopChange)
            lines.Add(submission.Subject switch
            {
                "Photos" => "Фотографии",
                "Contacts" => "Контакты",
                "Description" => "Описание",
                "Tags" => "Теги",
                "Roasters" => "Обжарщики",
                "Equipment" => "Оборудование",
                "Menu" => "Меню",
                "BrewMethods" => "Способы заваривания",
                "OwnerEditorial" => "Предложение владельца",
                "CoffeeShelf" => "Кофейная полка",
                _ => "Правки карточки"
            });
        if (submission.Kind == ModerationSubmissionKind.ShopIssue)
            lines.Add(submission.Subject switch
            {
                "OutdatedMenu" => "Устаревшее меню",
                "ShopClosed" => "Кофейня закрыта",
                "IncorrectAddress" => "Неверный адрес",
                "WrongOpeningHours" => "Неверный график",
                "IncorrectPhotos" => "Неверные фото",
                _ => "Другая проблема"
            });
        if (review is not null)
        {
            lines.Add(review.ModerationStatus switch
            {
                ModerationStatus.Approved when review.ModeratedBy is null => "Одобрен автоматически",
                ModerationStatus.Approved => "Одобрен",
                ModerationStatus.Rejected => "Отклонён",
                _ => "Ожидает решения"
            });
            if (!string.IsNullOrWhiteSpace(review.UserName))
                lines.Add($"Автор: {OneLine(review.UserName, 100)}");
            lines.Add($"Текст: {(string.IsNullOrWhiteSpace(review.Comment) ? "нет" : review.Comment)}");
            lines.Add($"Фото: {review.ReviewPhotos.Count} · Версия: {review.ContentRevision}");
        }
        else if (!string.IsNullOrWhiteSpace(submission.Details))
            lines.Add(OneLine(submission.Details, 500));
        return string.Join('\n', lines);
    }

    private static string OneLine(string value, int maxLength)
    {
        var line = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= maxLength) return line;
        var end = char.IsHighSurrogate(line[maxLength - 2]) ? maxLength - 2 : maxLength - 1;
        return line[..end] + "…";
    }
}
