namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    public static class CaptchaConstants
    {
        /// <summary>
        /// The request header that carries the captcha token the client got from the provider's widget.
        /// </summary>
        public const string TokenHeaderName = "X-Captcha-Token";

        /// <summary>
        /// The form parameter that carries the token for clients that cannot set headers (for example, a plain form post to /connect/token).
        /// </summary>
        public const string TokenParameterName = "captcha_token";

        /// <summary>
        /// The response header that names the reason of a refusal: required, invalid or unavailable. Edges and monitoring read it without parsing the body.
        /// </summary>
        public const string ResultHeaderName = "X-Captcha-Result";

        public static class ErrorCodes
        {
            public const string Required = "CAPTCHA_REQUIRED";
            public const string Invalid = "CAPTCHA_INVALID";
            public const string Unavailable = "CAPTCHA_UNAVAILABLE";
        }

        /// <summary>
        /// Operations the platform protects. Modules name their own operations (for example, a GraphQL field name).
        /// </summary>
        public static class Operations
        {
            /// <summary>
            /// Prefix of a token request operation; the grant type follows, for example "sign-in:password".
            /// </summary>
            public const string SignInPrefix = "sign-in:";

            public const string SignInPassword = SignInPrefix + "password";

            /// <summary>
            /// The back office cookie sign-in (api/platform/security/login).
            /// </summary>
            public const string BackOfficeSignIn = "sign-in:back-office";

            public const string RequestPasswordReset = "request-password-reset";
        }
    }
}
