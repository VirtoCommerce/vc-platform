using System.Collections.Generic;
using System.Security.Claims;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Decides whether a principal may manage another user's account: its profile, password, lockout, tokens, sessions,
/// API keys and deletion.
/// </summary>
public interface IUserAccountManagementAuthorizer
{
    /// <summary>
    /// Returns the reasons the principal may not manage the account of <paramref name="user"/>; an empty list when it may.
    /// An administrator account needs platform:security:update:administrator. Any other account needs, for each of its
    /// <paramref name="roles"/>, a role of the principal whose platform:security:update:role allows that role for the
    /// account type, and the user management permissions the role carries, at least as widely: the principal could have
    /// granted that access itself, so taking over the account gives it nothing new.
    /// </summary>
    IList<string> GetDenialReasons(ClaimsPrincipal principal, ApplicationUser user, IList<Role> roles);

    /// <summary>
    /// True when the principal may manage administrator accounts: it is an administrator or has
    /// platform:security:update:administrator.
    /// </summary>
    bool CanManageAdministrators(ClaimsPrincipal principal);
}
