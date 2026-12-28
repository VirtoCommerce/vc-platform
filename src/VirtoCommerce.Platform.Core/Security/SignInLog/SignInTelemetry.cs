using System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Platform.Core.Security.SignInLog;

/// <summary>
/// Puts the outcome of a refused sign-in on the request activity, so monitoring can tell a wrong password from a captcha refusal
/// and from the first step of a two-factor sign-in: all three answer 400. Never holds a login, an e-mail or a token.
/// </summary>
public static class SignInTelemetry
{
    public const string ResultTagName = "vc.sign_in.result";

    public static class Results
    {
        public const string Failed = "failed";
        public const string MfaRequired = "mfa_required";
        public const string CaptchaRequired = "captcha_required";
        public const string CaptchaInvalid = "captcha_invalid";
        public const string CaptchaUnavailable = "captcha_unavailable";
    }

    public static void SetSignInResult(this HttpContext context, string result)
    {
        context?.Features.Get<IHttpActivityFeature>()?.Activity?.SetTag(ResultTagName, result);
    }

    /// <summary>
    /// Records a captcha refusal; operations other than a sign-in are left alone.
    /// </summary>
    public static void SetSignInResult(this HttpContext context, string operation, CaptchaCheckStatus status)
    {
        if (operation?.StartsWith(CaptchaConstants.Operations.SignInPrefix, StringComparison.OrdinalIgnoreCase) != true)
        {
            return;
        }

        var result = status switch
        {
            CaptchaCheckStatus.Required => Results.CaptchaRequired,
            CaptchaCheckStatus.Invalid => Results.CaptchaInvalid,
            CaptchaCheckStatus.Unavailable => Results.CaptchaUnavailable,
            _ => null,
        };

        if (result != null)
        {
            context.SetSignInResult(result);
        }
    }
}
