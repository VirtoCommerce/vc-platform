namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    public enum CaptchaCheckStatus
    {
        /// <summary>
        /// Captcha is off for the operation, or the current activity does not call for it.
        /// </summary>
        NotRequired,

        /// <summary>
        /// The token was checked by the provider and accepted.
        /// </summary>
        Passed,

        /// <summary>
        /// The operation needs a token and the request has none.
        /// </summary>
        Required,

        /// <summary>
        /// The token was rejected: wrong, expired, used before, or below the minimum score.
        /// </summary>
        Invalid,

        /// <summary>
        /// The provider could not be reached. The request is refused (fail closed).
        /// </summary>
        Unavailable,
    }
}
