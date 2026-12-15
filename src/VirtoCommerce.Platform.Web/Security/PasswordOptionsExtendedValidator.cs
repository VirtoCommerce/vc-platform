using System;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// Checks <see cref="PasswordOptionsExtended.ResetPasswordBaseUrl"/>: empty, or an absolute http(s) address without query or fragment.
/// </summary>
public class PasswordOptionsExtendedValidator : IValidateOptions<PasswordOptionsExtended>
{
    public ValidateOptionsResult Validate(string name, PasswordOptionsExtended options)
    {
        var baseUrl = options?.ResetPasswordBaseUrl;
        if (string.IsNullOrEmpty(baseUrl))
        {
            return ValidateOptionsResult.Success;
        }

        return IsAbsoluteHttpUrl(baseUrl)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail($"IdentityOptions:Password:ResetPasswordBaseUrl must be an absolute http or https address without query or fragment, but is '{baseUrl}'.");
    }

    private static bool IsAbsoluteHttpUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var isHttp = uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;

        return isHttp && string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment);
    }
}
