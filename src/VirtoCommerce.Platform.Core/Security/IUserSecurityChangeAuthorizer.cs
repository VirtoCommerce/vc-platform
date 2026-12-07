using System.Collections.Generic;
using System.Security.Claims;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Decides whether a principal may change a user's roles, account type and administrator flag.
/// </summary>
public interface IUserSecurityChangeAuthorizer
{
    /// <summary>
    /// Returns the reasons the change is denied; an empty list when it is allowed.
    /// </summary>
    IList<string> GetDenialReasons(ClaimsPrincipal principal, UserSecurityChange change);

    /// <summary>
    /// Returns the reasons the principal may not assign or remove <paramref name="role"/> (with its stored permissions)
    /// for a user whose account type is <paramref name="storedAccountType"/> and becomes <paramref name="newAccountType"/>;
    /// an empty list when it may.
    /// </summary>
    IList<string> GetRoleDenialReasons(ClaimsPrincipal principal, Role role, string storedAccountType, string newAccountType);
}
