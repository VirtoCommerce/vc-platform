namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// The guard's decision. A refusal carries what the client needs to show the widget and repeat the request.
    /// </summary>
    public class CaptchaCheckResult
    {
        /// <summary>
        /// A new "not required" result each time: results are mutable, so a shared instance could be changed by one caller for all.
        /// </summary>
        public static CaptchaCheckResult NotRequired => new() { Status = CaptchaCheckStatus.NotRequired };

        public CaptchaCheckStatus Status { get; set; }

        /// <summary>
        /// True when the request must not be executed.
        /// </summary>
        public bool IsRejected => Status is CaptchaCheckStatus.Required or CaptchaCheckStatus.Invalid or CaptchaCheckStatus.Unavailable;

        /// <summary>
        /// The provider the client must use: Turnstile, ReCaptchaV3, HCaptcha or Simulator.
        /// </summary>
        public string Provider { get; set; }

        /// <summary>
        /// The public site key for the provider's widget.
        /// </summary>
        public string SiteKey { get; set; }

        /// <summary>
        /// The action name the widget passes to the provider (reCAPTCHA v3 and Turnstile check it).
        /// </summary>
        public string Action { get; set; }

        /// <summary>
        /// A short description for logs and developers; not meant for end users.
        /// </summary>
        public string Message { get; set; }

        public string ErrorCode => Status switch
        {
            CaptchaCheckStatus.Required => CaptchaConstants.ErrorCodes.Required,
            CaptchaCheckStatus.Invalid => CaptchaConstants.ErrorCodes.Invalid,
            CaptchaCheckStatus.Unavailable => CaptchaConstants.ErrorCodes.Unavailable,
            _ => null,
        };

        /// <summary>
        /// The value of the X-Captcha-Result response header.
        /// </summary>
        public string ResultHeaderValue => Status switch
        {
            CaptchaCheckStatus.Required => "required",
            CaptchaCheckStatus.Invalid => "invalid",
            CaptchaCheckStatus.Unavailable => "unavailable",
            _ => null,
        };
    }
}
