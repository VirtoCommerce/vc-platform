using System.Collections.Generic;
using System.Security.Claims;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Decides whether a principal may manage the sign-in methods (platform:security:update:signInMethods) or the sign-in
/// keys (platform:security:update:signInKeys) of users of an account type.
/// </summary>
public interface IUserSignInMethodsAuthorizer
{
    /// <summary>
    /// Returns the reasons the principal may not use the permission for users of the account type; an empty list when it
    /// may. A role of the principal must have the permission without <see cref="AccountTypeScope"/> or with a scope for
    /// the account type. An administrator account also needs platform:security:update:administrator.
    /// </summary>
    IList<string> GetDenialReasons(ClaimsPrincipal principal, string permissionName, string accountType, bool isAdministratorAccount);
}
