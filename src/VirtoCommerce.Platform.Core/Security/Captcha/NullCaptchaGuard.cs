using System.Threading;
using System.Threading.Tasks;

namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// The guard used when no captcha module is installed: every operation runs as before.
    /// </summary>
    public class NullCaptchaGuard : ICaptchaGuard
    {
        public Task<CaptchaCheckResult> CheckAsync(CaptchaRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(CaptchaCheckResult.NotRequired);
        }
    }
}
