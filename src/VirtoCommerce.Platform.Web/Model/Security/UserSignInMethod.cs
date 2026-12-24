using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Web.Model.Security;

/// <summary>
/// A sign-in method of a user, with where its state comes from.
/// </summary>
public class UserSignInMethod : SignInMethod
{
    /// <summary>
    /// The account has a setting of its own for the method; otherwise the method follows the defaults of the account type.
    /// </summary>
    public bool IsCustom { get; set; }

    /// <summary>
    /// Whether the method is enabled for the account without a setting of its own.
    /// </summary>
    public bool IsActiveByDefault { get; set; }

    public static UserSignInMethod FromSignInMethod(SignInMethod method)
    {
        return new UserSignInMethod
        {
            Kind = method.Kind,
            Name = method.Name,
            DisplayName = method.DisplayName,
            LogoUrl = method.LogoUrl,
            Priority = method.Priority,
            IsActive = method.IsActive,
            CanCreateKey = method.CanCreateKey,
            CanRenameKey = method.CanRenameKey,
            CanDeleteKey = method.CanDeleteKey,
            Keys = method.Keys,
        };
    }
}
