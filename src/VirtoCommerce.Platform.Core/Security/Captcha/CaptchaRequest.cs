namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// What a protected operation tells the captcha guard about the request it is going to execute.
    /// </summary>
    public class CaptchaRequest
    {
        /// <summary>
        /// The protected operation, for example "sign-in:password", "request-password-reset" or a GraphQL field name.
        /// </summary>
        public string Operation { get; set; }

        /// <summary>
        /// The type of the object whose settings apply, for example "Store". Empty for the global settings.
        /// </summary>
        public string ScopeType { get; set; }

        /// <summary>
        /// The id of the object whose settings apply, for example a store id. An unknown id falls back to the global settings.
        /// Empty while <see cref="ScopeType"/> is set: the object is not known yet, so the strictest settings of any object apply.
        /// </summary>
        public string ScopeId { get; set; }

        /// <summary>
        /// Who the operation is about: the login or e-mail being signed in, registered or sent a message. Used to count attempts per account or address.
        /// </summary>
        public string Subject { get; set; }

        /// <summary>
        /// The captcha token. When empty, the guard reads it from the request header or form.
        /// </summary>
        public string Token { get; set; }
    }
}
