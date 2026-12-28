using System.Collections.Generic;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core.Security.Captcha;

namespace VirtoCommerce.Platform.Security.OpenIddict
{
    public class TokenResponse : OpenIddictResponse
    {
        public string UserId { get; set; }

        public int? LockoutSecondsRemaining { get; set; }

        /// <summary>
        /// Set when the request was refused for a captcha: what the client needs to show the widget and repeat the request.
        /// </summary>
        public CaptchaChallenge Captcha { get; set; }

        public IList<IdentityError> Errors
        {
            get
            {
                var errors = new List<IdentityError>();
                if (Code != null)
                {
                    errors.Add(new IdentityError
                    {
                        Code = Code,
                        Description = ErrorDescription
                    });
                }
                return errors;
            }
        }
    }
}
