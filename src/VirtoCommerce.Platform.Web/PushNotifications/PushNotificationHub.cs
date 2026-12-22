using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VirtoCommerce.Platform.Core.PushNotifications;

namespace VirtoCommerce.Platform.Web.PushNotifications
{
    /// <summary>
    /// Every notification goes to its creator: the <c>Send</c> method to the creator's user, and the <c>SendSystemEvents</c>
    /// broadcast to the creator's group. A connection joins one group per creator whose notifications it reads: its own user name
    /// and what the registered <see cref="IPushNotificationAudienceProvider"/>s add. No connection receives other users' notifications,
    /// administrators included. The groups are set when the connection starts: a changed audience applies on reconnect.
    /// </summary>
    [Authorize]
    public class PushNotificationHub : Hub
    {
        private readonly IEnumerable<IPushNotificationAudienceProvider> _audienceProviders;
        private readonly ILogger<PushNotificationHub> _logger;

        public PushNotificationHub(IEnumerable<IPushNotificationAudienceProvider> audienceProviders)
            : this(audienceProviders, null)
        {
        }

        [ActivatorUtilitiesConstructor]
        public PushNotificationHub(IEnumerable<IPushNotificationAudienceProvider> audienceProviders, ILogger<PushNotificationHub> logger)
        {
            _audienceProviders = audienceProviders ?? [];
            _logger = logger ?? NullLogger<PushNotificationHub>.Instance;
        }

        public static string GetCreatorGroupName(string creator)
        {
            // User names are unique by their normalized (upper case) form, and SignalR group names are case-sensitive
            return $"Creator:{creator.ToUpperInvariant()}";
        }

        public override async Task OnConnectedAsync()
        {
            foreach (var groupName in await GetGroupNamesAsync())
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
            }

            await base.OnConnectedAsync();
        }

        protected virtual async Task<IList<string>> GetGroupNamesAsync()
        {
            var creators = new List<string> { Context.UserIdentifier };

            foreach (var audienceProvider in _audienceProviders)
            {
                // One failing provider must not close the hub for every user: the connection still gets its own notifications
                // and what the other providers admit.
                try
                {
                    creators.AddRange(await audienceProvider.GetCreatorsAsync(Context.User) ?? []);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Push notification audience provider {Provider} failed for {User}", audienceProvider.GetType().FullName, Context.UserIdentifier);
                }
            }

            return creators
                .Where(x => !string.IsNullOrEmpty(x))
                .Select(GetCreatorGroupName)
                .Distinct(StringComparer.Ordinal)
                .ToList();
        }
    }
}
