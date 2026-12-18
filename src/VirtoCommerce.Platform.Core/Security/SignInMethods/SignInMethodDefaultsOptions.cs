using System;
using System.Collections.Generic;
using System.Linq;
using VirtoCommerce.Platform.Core.Common;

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
/// "*" applies to the account types without an entry of their own. A method without a value is enabled, as without
/// these options. Administrators are not affected: a method is disabled for an administrator only by a setting of
/// the account itself.
/// </summary>
public class SignInMethodDefaultsOptions
{
    public const string SectionName = "SignInMethodDefaults";

    public const string AnyAccountType = "*";

    public Dictionary<string, Dictionary<string, bool>> AccountTypes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The configured value for the method and account type, or null when none is configured.
    /// </summary>
    public virtual bool? GetValue(string accountType, string signInMethodName)
    {
        if (string.IsNullOrEmpty(signInMethodName) || AccountTypes == null)
        {
            return null;
        }

        return FindValue(FindMethods(accountType), signInMethodName)
            ?? FindValue(FindMethods(AnyAccountType), signInMethodName);
    }

    protected virtual Dictionary<string, bool> FindMethods(string accountType)
    {
        if (string.IsNullOrEmpty(accountType))
        {
            return null;
        }

        return AccountTypes.FirstOrDefault(x => x.Key.EqualsIgnoreCase(accountType)).Value;
    }

    protected static bool? FindValue(Dictionary<string, bool> methods, string signInMethodName)
    {
        if (methods == null)
        {
            return null;
        }

        foreach (var (name, isActive) in methods)
        {
            if (name.EqualsIgnoreCase(signInMethodName))
            {
                return isActive;
            }
        }

        return null;
    }
}
