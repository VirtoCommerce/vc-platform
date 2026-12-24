using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Security.Services;

public class UserLockoutService(
    UserManager<ApplicationUser> userManager,
    IUserSessionsService userSessionsService,
    ILogger<UserLockoutService> logger)
    : IUserLockoutService
{
    public virtual async Task<IdentityResult> LockAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var result = await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MaxValue);

        if (!result.Succeeded)
        {
            return result;
        }

        if (!await TryTerminateSessionsAsync(user.Id))
        {
            logger.LogError("User {UserId} is locked, but their sessions could not be terminated", user.Id);

            return IdentityResult.Failed(CommonErrorDescriber.SessionsNotTerminated());
        }

        return result;
    }

    public virtual async Task<IdentityResult> UnlockAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        await userManager.ResetAccessFailedCountAsync(user);

        return await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MinValue);
    }

    private async Task<bool> TryTerminateSessionsAsync(string userId)
    {
        try
        {
            await userSessionsService.TerminateAllUserSessionsOrThrow(userId);

            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Failed to terminate sessions of user {UserId}", userId);

            return false;
        }
    }
}
