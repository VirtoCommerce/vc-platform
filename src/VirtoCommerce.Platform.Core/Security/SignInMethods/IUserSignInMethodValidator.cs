using System.Threading.Tasks;
using VirtoCommerce.Platform.Core.Security.SignInLog;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

/// <summary>
/// Decides whether a user may sign in with a sign-in method, or get a key for it (for the Password method: set,
/// change or reset a password). The default reads the methods enabled for the user (<see cref="IUserAuthenticationService"/>)
/// and, for a method the user has no setting for, the defaults of the account type (<see cref="SignInMethodDefaultsOptions"/>);
/// replace it to add rules of your own.
/// </summary>
public interface IUserSignInMethodValidator
{
    /// <param name="user">The user signing in.</param>
    /// <param name="signInMethodName">The sign-in method name, as <see cref="SignInMethod.Name"/> gives it: Password, an external authentication scheme, Passkey, Otp...</param>
    Task<bool> IsAllowedAsync(ApplicationUser user, string signInMethodName);

    /// <summary>
    /// Whether the method is enabled for the user when the user has no setting of its own for it.
    /// </summary>
    bool IsActiveByDefault(ApplicationUser user, string signInMethodName)
    {
        return true;
    }

    /// <summary>
    /// Why the user may not sign in with the method, as a <see cref="SignInFailureReason"/> for the sign-in log; null when the user may.
    /// </summary>
    async Task<string> GetDenialReasonAsync(ApplicationUser user, string signInMethodName)
    {
        return await IsAllowedAsync(user, signInMethodName)
            ? null
            : SignInFailureReason.SignInMethodDisabled;
    }
}
