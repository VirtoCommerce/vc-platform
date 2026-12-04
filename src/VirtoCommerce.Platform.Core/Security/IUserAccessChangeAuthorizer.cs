using System.Collections.Generic;
using System.Security.Claims;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Decides whether a principal may make a change to a user's access: add or remove roles, change the account type,
/// set or clear the administrator flag, or change an administrator account.
/// </summary>
public interface IUserAccessChangeAuthorizer
{
    /// <summary>
    /// Returns the reasons the change is refused; an empty list when it is allowed.
    /// </summary>
    IList<string> GetRefusals(ClaimsPrincipal principal, UserAccessChange change);

    /// <summary>
    /// True when the principal may change an administrator account (password, lock, delete, profile).
    /// </summary>
    bool CanManageAdministrators(ClaimsPrincipal principal);

    /// <summary>
    /// True when the principal may create, change or delete roles. <paramref name="permission"/> is one of
    /// platform:security:roles:create, platform:security:roles:update or platform:security:roles:delete.
    /// </summary>
    bool CanManageRoles(ClaimsPrincipal principal, string permission);
}
