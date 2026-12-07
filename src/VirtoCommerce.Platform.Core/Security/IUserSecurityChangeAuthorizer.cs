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
}
