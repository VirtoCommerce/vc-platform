using System.Threading;
using System.Threading.Tasks;

namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// Decides whether a protected anonymous operation may run: whether a captcha is needed now and, if so, whether the request's token is valid.
    /// The platform registers <see cref="NullCaptchaGuard"/>, which never asks for a captcha; a captcha module replaces it.
    /// </summary>
    public interface ICaptchaGuard
    {
        Task<CaptchaCheckResult> CheckAsync(CaptchaRequest request, CancellationToken cancellationToken = default);
    }
}
