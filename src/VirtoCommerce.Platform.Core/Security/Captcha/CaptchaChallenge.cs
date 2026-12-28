namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// The part of a refusal a client reads to show the widget and repeat the request with a token.
    /// </summary>
    public class CaptchaChallenge
    {
        public string Code { get; set; }

        public string Provider { get; set; }

        public string SiteKey { get; set; }

        public string Action { get; set; }
    }
}
