using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.SignInMethods;

/// <summary>
/// A method is allowed as the scheme stored for the user says; without one, as the defaults of the account type say,
/// and allowed when they say nothing.
/// </summary>
public class UserSignInMethodValidator(
    IUserAuthenticationService userAuthenticationService,
    IOptions<SignInMethodDefaultsOptions> defaultsOptions = null)
    : IUserSignInMethodValidator
{
    /// <summary>
    /// Override to add a rule of your own: every sign-in asks <see cref="GetDenialReasonAsync"/>, which refuses whatever
    /// this method refuses.
    /// </summary>
    public virtual async Task<bool> IsAllowedAsync(ApplicationUser user, string signInMethodName)
    {
        return await GetStoredOrDefaultDenialReasonAsync(user, signInMethodName) == null;
    }

    public virtual bool IsActiveByDefault(ApplicationUser user, string signInMethodName)
    {
        // An administrator is not locked out by a default: only a setting of the account itself disables a method
        if (user == null || user.IsAdministrator)
        {
            return true;
        }

        return defaultsOptions?.Value?.GetValue(user.UserType, signInMethodName) ?? true;
    }

    public virtual async Task<string> GetDenialReasonAsync(ApplicationUser user, string signInMethodName)
    {
        var reason = await GetStoredOrDefaultDenialReasonAsync(user, signInMethodName);
        if (reason != null)
        {
            return reason;
        }

        // A subclass may refuse more in IsAllowedAsync
        return await IsAllowedAsync(user, signInMethodName) ? null : SignInFailureReason.SignInMethodDisabled;
    }

    /// <summary>
    /// The reason from the account's own setting for the method, else from the defaults of its account type; null when
    /// both allow it.
    /// </summary>
    protected virtual async Task<string> GetStoredOrDefaultDenialReasonAsync(ApplicationUser user, string signInMethodName)
    {
        if (user == null || string.IsNullOrEmpty(user.Id) || string.IsNullOrEmpty(signInMethodName))
        {
            return null;
        }

        var schemes = await userAuthenticationService.GetUserSchemesAsync(user.Id, clone: false);
        var scheme = schemes.FirstOrDefault(x => x.Name.EqualsIgnoreCase(signInMethodName));

        if (scheme != null)
        {
            return scheme.IsActive ? null : SignInFailureReason.SignInMethodDisabled;
        }

        return IsActiveByDefault(user, signInMethodName) ? null : SignInFailureReason.SignInMethodDisabledByDefault;
    }
}
