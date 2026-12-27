using CoffeePeek.Account.Domain.Entities.Notifications;
using CoffeePeek.Contract.Dtos.Notifications;

namespace CoffeePeek.Account.Application.Features.Notifications;

public interface IPushNotificationStore
{
    Task<NotificationAudienceDto> GetBroadcastAudienceAsync(CancellationToken ct);
    Task<NotificationBroadcastDto> EnqueueBroadcastAsync(Guid id, Guid adminId, string title, string body, CancellationToken ct);
    Task<IReadOnlyList<NotificationBroadcastDto>> GetBroadcastsAsync(CancellationToken ct);
    Task<bool> QueueBroadcastBatchAsync(CancellationToken ct);
    Task<NotificationPageDto> GetInboxAsync(Guid userId, Guid? before, int pageSize, CancellationToken ct);
    Task<NotificationDto> GetNotificationAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task MarkAllReadAsync(Guid userId, Guid throughId, CancellationToken ct);
    Task<PushSettingsDto> GetPushSettingsAsync(Guid userId, CancellationToken ct);
    Task SetPushEnabledAsync(Guid userId, bool enabled, CancellationToken ct);
    Task SetCityAsync(Guid userId, Guid? cityId, CancellationToken ct);
    Task<Guid?> QueueNewShopBatchAsync(Guid shopId, string name, DateTime publishedAtUtc, Guid? afterUserId, CancellationToken ct,
        Guid? cityId = null);
    Task RegisterDeviceAsync(Guid userId, Guid installationId, string token, CancellationToken ct);
    Task RegisterDeviceWithStreakAsync(Guid userId, Guid installationId, string token, StreakDeviceRegistration registration, CancellationToken ct);
    Task RemoveDeviceAsync(Guid userId, Guid installationId, CancellationToken ct);
    Task<NotificationPreferencesDto> GetPreferencesAsync(Guid userId, CancellationToken ct);
    Task SetPreferencesAsync(Guid userId, NotificationPreferencesDto preferences, CancellationToken ct);
    Task RecordActivityAsync(Guid userId, DateTime atUtc, bool checkIn, CancellationToken ct);
    /// <summary>Plans streak reminders again without recording a visit.</summary>
    Task RecalculateStreakAsync(Guid userId, CancellationToken ct);
    Task EnqueueAsync(PushNotification notification, CancellationToken ct);
    Task QueueRemindersAsync(int inactiveDays, int repeatDays, CancellationToken ct);
    Task<PushDispatch?> ClaimAsync(CancellationToken ct);
    Task CompleteAsync(PushDispatch dispatch, PushSendResult result, CancellationToken ct);
    Task PurgeAsync(CancellationToken ct);
    Task<PushNotificationTemplate> GetTemplateAsync(PushNotificationCategory category, CancellationToken ct);
    Task<IReadOnlyList<NotificationTemplateDto>> GetTemplatesAsync(CancellationToken ct);
    Task SetTemplateAsync(PushNotificationTemplate template, CancellationToken ct);
}
