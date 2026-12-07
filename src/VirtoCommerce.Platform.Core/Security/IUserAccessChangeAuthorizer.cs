using System.Collections.Generic;
using System.Security.Claims;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Decides whether a principal may change a user's access (add or remove roles, change the account type, set or clear
/// the administrator flag) and whether it may manage another user's account at all (profile, password, lock, tokens,
/// sessions, API keys, delete). The role endpoints check platform:security:roles:create / update / delete through
/// IAuthorizationService.
/// </summary>
public interface IUserAccessChangeAuthorizer
{
    /// <summary>
    /// Returns the reasons the change of the user's access is denied; an empty list when it is allowed.
    /// </summary>
    IList<string> GetDenialReasons(ClaimsPrincipal principal, UserAccessChange change);

    /// <summary>
    /// Returns the reasons the principal may not manage the account of <paramref name="user"/>; an empty list when it may.
    /// An administrator account needs platform:security:update:administrator. Any other account needs a
    /// platform:security:update:role grant that allows every role the account has (<paramref name="roleNames"/>) for its
    /// account type: the principal could have granted that access itself, so taking over the account gives it nothing new.
    /// </summary>
    IList<string> GetUserManagementDenialReasons(ClaimsPrincipal principal, ApplicationUser user, IEnumerable<string> roleNames);

    /// <summary>
    /// True when the principal may manage administrator accounts: it is an administrator or has
    /// platform:security:update:administrator.
    /// </summary>
    bool CanManageAdministrators(ClaimsPrincipal principal);
}
