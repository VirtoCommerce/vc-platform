using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Jobs;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Security;

namespace VirtoCommerce.Platform.Web.Security.BackgroundJobs
{
    public class AutoAccountLockoutJob(
        IUserSearchService userSearchService,
        IUserLockoutService userLockoutService,
        IOptions<LockoutOptionsExtended> lockoutOptions,
        ILogger<AutoAccountLockoutJob> logger)
        : IBackgroundJobHandler<AutoAccountLockoutJobPayload>
    {
        private const int DefaultPageSize = 100;

        private readonly IUserSearchService _userSearchService = userSearchService;
        private readonly IUserLockoutService _userLockoutService = userLockoutService;
        private readonly LockoutOptionsExtended _lockoutOptions = lockoutOptions.Value;
        private readonly ILogger<AutoAccountLockoutJob> _logger = logger;

        public Task Execute(AutoAccountLockoutJobPayload payload, IJobExecutionContext context, CancellationToken cancellationToken = default)
            => Process(cancellationToken);

        // Concurrency protection (previously Hangfire's [DisableConcurrentExecution(10)]) is now an
        // engine-level concern owned by the background-job engine module.
        public async Task Process(CancellationToken cancellationToken)
        {
            var lastLoginCutoff = DateTime.UtcNow.AddDays(-_lockoutOptions.LockoutMaximumDaysFromLastLogin);
            var batchSize = _lockoutOptions.AutoAccountsLockoutJobBatchSize;
            var unlimited = batchSize <= 0;
            var pageSize = unlimited ? DefaultPageSize : batchSize;

            var matched = 0;
            var locked = 0;
            var failed = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var users = await FetchPageAsync(lastLoginCutoff, skip: failed, take: pageSize);

                if (users.Count == 0)
                {
                    break;
                }

                foreach (var user in users)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    matched++;

                    if (await TryLockUserAsync(user))
                    {
                        locked++;
                    }
                    else
                    {
                        failed++;
                    }
                }

                if (!unlimited)
                {
                    break;
                }
            }

            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation(
                    "AutoAccountLockoutJob completed: matched={Matched}, locked={Locked}, failed={Failed}",
                    matched, locked, failed);
            }
        }

        private async Task<IList<ApplicationUser>> FetchPageAsync(DateTime lastLoginCutoff, int skip, int take)
        {
            var criteria = new UserSearchCriteria
            {
                OnlyUnlocked = true,
                LoginEndDate = lastLoginCutoff,
                Skip = skip,
                Take = take,
            };

            var result = await _userSearchService.SearchUsersAsync(criteria);

            return result.Results;
        }

        private async Task<bool> TryLockUserAsync(ApplicationUser user)
        {
            try
            {
                var result = await _userLockoutService.LockAsync(user);

                if (result.Succeeded)
                {
                    return true;
                }

                var errors = result.Errors;

                if (errors.Any(x => x.Code == CommonErrorDescriber.SessionsNotTerminated().Code))
                {
                    _logger.LogWarning(
                        "AutoAccountLockoutJob: user {UserId} {UserName} is locked, but their sessions could not be terminated",
                        user.Id, user.UserName);
                    return true;
                }

                _logger.LogWarning(
                    "AutoAccountLockoutJob: failed to lock user {UserId} {UserName}: {@Errors}",
                    user.Id, user.UserName, errors);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "AutoAccountLockoutJob: exception locking user {UserId} {UserName}",
                    user.Id, user.UserName);

                return false;
            }
        }
    }
}
