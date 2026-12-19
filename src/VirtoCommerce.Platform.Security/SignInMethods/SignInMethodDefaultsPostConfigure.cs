using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.SignInMethods;

/// <summary>
/// The configuration binder makes case-sensitive dictionaries; account types and sign-in method names are not, so both
/// levels of <see cref="SignInMethodDefaultsOptions.AccountTypes"/> are rebuilt case-insensitive.
/// </summary>
public class SignInMethodDefaultsPostConfigure : IPostConfigureOptions<SignInMethodDefaultsOptions>
{
    public virtual void PostConfigure(string name, SignInMethodDefaultsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.AccountTypes = (options.AccountTypes ?? [])
            .Where(x => !string.IsNullOrEmpty(x.Key))
            .ToDictionary(
                x => x.Key,
                x => new Dictionary<string, bool>(x.Value ?? [], StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);
    }
}
