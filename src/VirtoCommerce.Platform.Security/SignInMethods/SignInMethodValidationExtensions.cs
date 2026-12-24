using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.SignInMethods;

public static class SignInMethodValidationExtensions
{
    /// <summary>
    /// Whether the registered <see cref="IUserSignInMethodValidator"/> allows the user to sign in with the method; true
    /// when none is registered. Resolved from the request services, so that sign-in handlers that modules derive from
    /// keep their constructors.
    /// </summary>
    public static Task<bool> IsSignInMethodAllowedAsync(this IServiceProvider services, ApplicationUser user, string signInMethodName)
    {
        var validator = services?.GetService<IUserSignInMethodValidator>();
        return validator == null
            ? Task.FromResult(true)
            : validator.IsAllowedAsync(user, signInMethodName);
    }

    /// <summary>
    /// Whether the method is enabled for the user when the account has no setting of its own for it (the defaults of its
    /// account type); true when no <see cref="IUserSignInMethodValidator"/> is registered. Needs no stored account.
    /// </summary>
    public static bool IsSignInMethodActiveByDefault(this IServiceProvider services, ApplicationUser user, string signInMethodName)
    {
        var validator = services?.GetService<IUserSignInMethodValidator>();
        return validator?.IsActiveByDefault(user, signInMethodName) ?? true;
    }

    /// <summary>
    /// Why the registered <see cref="IUserSignInMethodValidator"/> refuses the method to the user, as a sign-in failure
    /// reason; null when it allows it or none is registered.
    /// </summary>
    public static Task<string> GetSignInMethodDenialReasonAsync(this IServiceProvider services, ApplicationUser user, string signInMethodName)
    {
        var validator = services?.GetService<IUserSignInMethodValidator>();
        return validator == null
            ? Task.FromResult<string>(null)
            : validator.GetDenialReasonAsync(user, signInMethodName);
    }
}
