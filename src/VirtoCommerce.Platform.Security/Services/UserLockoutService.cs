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
    public const string SessionsNotTerminatedErrorCode = "SessionsNotTerminated";

    public virtual async Task<IdentityResult> LockAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var result = await userManager.SetLockoutEndDateAsync(user, DateTime.MaxValue.ToUniversalTime());

        if (!result.Succeeded)
        {
            return result;
        }

        try
        {
            await userSessionsService.TerminateAllUserSessions(user.Id);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "User {UserId} is locked, but its sessions could not be terminated", user.Id);

            return IdentityResult.Failed(new IdentityError
            {
                Code = SessionsNotTerminatedErrorCode,
                Description = "The user is locked, but its sessions could not be terminated. Repeat the operation.",
            });
        }

        return result;
    }

    public virtual async Task<IdentityResult> UnlockAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        await userManager.ResetAccessFailedCountAsync(user);

        return await userManager.SetLockoutEndDateAsync(user, DateTimeOffset.MinValue.ToUniversalTime());
    }
}
