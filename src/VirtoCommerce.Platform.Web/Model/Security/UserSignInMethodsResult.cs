using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Web.Model.Security;

/// <summary>
/// The sign-in methods of a user, with what the current user may do with them.
/// </summary>
public class UserSignInMethodsResult
{
    public string UserId { get; set; }

    public string UserName { get; set; }

    public string AccountType { get; set; }

    /// <summary>
    /// The methods with the keys of the user; <see cref="SignInMethod.IsActive"/> says whether the method is enabled for the user,
    /// <see cref="UserSignInMethod.IsCustom"/> whether by a setting of the account or by the defaults of the account type.
    /// </summary>
    public IList<UserSignInMethod> Methods { get; set; } = [];

    /// <summary>
    /// The current user may enable and disable the methods (platform:security:update:signInMethods).
    /// </summary>
    public bool CanUpdateMethods { get; set; }

    /// <summary>
    /// The current user may manage the keys: send a set-password link, unlink an SSO login, revoke a passkey
    /// (platform:security:update:signInKeys).
    /// </summary>
    public bool CanUpdateKeys { get; set; }

    /// <summary>
    /// The current user may set a temporary password (platform:security:update:credentials).
    /// </summary>
    public bool CanSetPassword { get; set; }

    /// <summary>
    /// The user has an email address a set-password link can be sent to.
    /// </summary>
    public bool HasEmail { get; set; }
}
