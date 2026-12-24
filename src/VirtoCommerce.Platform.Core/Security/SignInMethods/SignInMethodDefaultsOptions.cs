using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

/// <summary>
/// Whether a sign-in method is enabled for an account of an account type that has no setting of its own for the
/// method. Bound from the SignInMethodDefaults section, keyed by account type and then by sign-in method name:
/// <code>
/// "SignInMethodDefaults": {
///   "Manager": { "Password": false },
///   "*": { "Password": true }
/// }
/// </code>
/// "*" gives the value of each method that has no value for the account type, so with the example above a Manager has
/// Password off and every other type has it on. A method without a value for the type or "*" is enabled, as without
/// these options. Administrators are not affected: a method is disabled for an administrator only by a setting of
/// the account itself.
/// </summary>
public class SignInMethodDefaultsOptions
{
    public const string SectionName = "SignInMethodDefaults";

    public const string AnyAccountType = "*";

    /// <summary>
    /// The defaults by account type and then by sign-in method name. The platform makes both levels case-insensitive
    /// after binding (SignInMethodDefaultsPostConfigure); set case-insensitive dictionaries when you fill them in code.
    /// </summary>
    public Dictionary<string, Dictionary<string, bool>> AccountTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The configured value for the method and account type, or null when none is configured. An empty account type is
    /// looked up as Customer.
    /// </summary>
    public virtual bool? GetValue(string accountType, string signInMethodName)
    {
        if (string.IsNullOrEmpty(signInMethodName))
        {
            return null;
        }

        // An account without a type is a customer, as the platform treats it everywhere else
        if (string.IsNullOrEmpty(accountType))
        {
            accountType = nameof(UserType.Customer);
        }

        if (TryGetMethods(accountType, out var methods) && methods.TryGetValue(signInMethodName, out var isActive))
        {
            return isActive;
        }

        if (TryGetMethods(AnyAccountType, out var anyMethods) && anyMethods.TryGetValue(signInMethodName, out var isActiveForAny))
        {
            return isActiveForAny;
        }

        return null;
    }

    /// <summary>
    /// The methods configured for the account type, when there are any.
    /// </summary>
    protected virtual bool TryGetMethods(string accountType, [NotNullWhen(true)] out IReadOnlyDictionary<string, bool> methods)
    {
        methods = null;

        if (string.IsNullOrEmpty(accountType) || AccountTypes == null || !AccountTypes.TryGetValue(accountType, out var found) || found == null)
        {
            return false;
        }

        methods = found;
        return true;
    }
}
