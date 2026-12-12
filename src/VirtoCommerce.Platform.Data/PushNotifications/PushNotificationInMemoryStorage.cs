using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.PushNotifications;

namespace VirtoCommerce.Platform.Data.PushNotifications;

/// <summary>
/// Keeps notifications in process memory, by the same <see cref="PushNotificationStorageRules"/> as <see cref="RedisPushNotificationStorage"/>.
/// Used when no Redis is configured; each instance keeps its own notifications, and they are lost on restart.
/// Like Redis, it keeps a copy of each saved notification, never the sender's instance: a job that keeps changing its notification
/// changes the history only when it saves it again, and a search never sees a notification change while it runs.
/// </summary>
public class PushNotificationInMemoryStorage : IPushNotificationStorage
{
    private readonly Lock _lock = new();

    // In save order: a save of a known id moves the notification to the end, so the end holds the most recently saved.
    private readonly List<StoredNotification> _storage = [];
    private readonly PushNotificationOptions _options;
    private readonly TimeProvider _timeProvider;

    public PushNotificationInMemoryStorage(IOptions<PushNotificationOptions> options, TimeProvider timeProvider = null)
    {
        _options = options?.Value ?? new PushNotificationOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public virtual Task SavePushNotificationAsync(PushNotification notification)
    {
        ArgumentNullException.ThrowIfNull(notification);

        lock (_lock)
        {
            _storage.RemoveAll(x => x.Notification.Id == notification.Id);
            _storage.Add(new StoredNotification(Copy(notification), _timeProvider.GetUtcNow().UtcDateTime));

            RemoveExpired();
            RemoveOverLimit(notification.Creator);
        }

        return Task.CompletedTask;
    }

    public virtual Task<PushNotificationSearchResult> SearchPushNotificationsAsync(string userId, PushNotificationSearchCriteria criteria, CancellationToken cancellationToken = default)
    {
        List<PushNotification> userNotifications;
        lock (_lock)
        {
            userNotifications = GetStored(userId).ToList();
        }

        return Task.FromResult(PushNotificationSearch.Search(userNotifications, criteria));
    }

    public virtual Task<IList<PushNotification>> MarkAllAsReadAsync(string userId, CancellationToken cancellationToken = default)
    {
        IList<PushNotification> unread = [];
        lock (_lock)
        {
            var expiredBefore = PushNotificationStorageRules.GetExpiredBefore(_options, _timeProvider);

            for (var i = 0; i < _storage.Count; i++)
            {
                var stored = _storage[i];
                if (stored.Notification.Creator == userId && stored.Notification.IsNew && (expiredBefore == null || stored.SavedAt >= expiredBefore))
                {
                    // A new copy replaces the stored one in place, keeping its save time and order: a list a search returned
                    // earlier keeps the notification it read.
                    var read = Copy(stored.Notification);
                    read.IsNew = false;
                    _storage[i] = stored with { Notification = read };
                    unread.Add(read);
                }
            }
        }

        return Task.FromResult(unread);
    }

    /// <summary>
    /// Removes the notifications last saved more than <see cref="PushNotificationOptions.RetentionPeriod"/> ago. Called under the storage lock.
    /// </summary>
    protected virtual void RemoveExpired()
    {
        var expiredBefore = PushNotificationStorageRules.GetExpiredBefore(_options, _timeProvider);
        if (expiredBefore != null)
        {
            _storage.RemoveAll(x => x.SavedAt < expiredBefore);
        }
    }

    /// <summary>
    /// Keeps only the <see cref="PushNotificationOptions.MaxNotificationsPerUser"/> most recently saved notifications of the creator.
    /// Called under the storage lock.
    /// </summary>
    protected virtual void RemoveOverLimit(string creator)
    {
        var maxPerUser = PushNotificationStorageRules.GetMaxPerUser(_options);
        if (maxPerUser == 0)
        {
            return;
        }

        var creatorNotifications = _storage.Where(x => x.Notification.Creator == creator).ToList();
        var overLimit = creatorNotifications.Take(creatorNotifications.Count - maxPerUser).ToHashSet();

        if (overLimit.Count > 0)
        {
            _storage.RemoveAll(overLimit.Contains);
        }
    }

    // The creator's notifications saved within the retention period. Called under the storage lock.
    private IEnumerable<PushNotification> GetStored(string creator)
    {
        var expiredBefore = PushNotificationStorageRules.GetExpiredBefore(_options, _timeProvider);

        return _storage
            .Where(x => x.Notification.Creator == creator && (expiredBefore == null || x.SavedAt >= expiredBefore))
            .Select(x => x.Notification);
    }

    /// <summary>
    /// Returns the copy of <paramref name="notification"/> to keep, the same as Redis restores it. A notification whose type cannot
    /// be stored that way is kept as is.
    /// </summary>
    protected virtual PushNotification Copy(PushNotification notification)
    {
        try
        {
            return PushNotificationJsonSerializer.Deserialize(PushNotificationJsonSerializer.Serialize(notification)) ?? notification;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return notification;
        }
    }

    private sealed record StoredNotification(PushNotification Notification, DateTime SavedAt);
}
