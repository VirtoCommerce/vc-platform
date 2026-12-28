using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    public static class CaptchaHttpExtensions
    {
        /// <summary>
        /// The captcha token of the request: the X-Captcha-Token header, or the captcha_token form field.
        /// Reads the form synchronously when nothing has read it before; prefer <see cref="GetCaptchaTokenAsync"/>.
        /// </summary>
        public static string GetCaptchaToken(this HttpRequest request)
        {
            if (request == null)
            {
                return null;
            }

            var token = GetHeaderToken(request);
            return token == null && request.HasFormContentType
                ? GetFormToken(request.Form)
                : token;
        }

        /// <summary>
        /// The captcha token of the request: the X-Captcha-Token header, or the captcha_token form field.
        /// </summary>
        public static async Task<string> GetCaptchaTokenAsync(this HttpRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return null;
            }

            var token = GetHeaderToken(request);
            return token == null && request.HasFormContentType
                ? GetFormToken(await request.ReadFormAsync(cancellationToken))
                : token;
        }

        private static string GetHeaderToken(HttpRequest request) => Normalize(request.Headers[CaptchaConstants.TokenHeaderName]);

        private static string GetFormToken(IFormCollection form) => Normalize(form[CaptchaConstants.TokenParameterName]);

        private static string Normalize(string token) => string.IsNullOrWhiteSpace(token) ? null : token.Trim();

        /// <summary>
        /// The HTTP status of a refusal: 503 when the provider is down, 403 otherwise.
        /// </summary>
        public static int GetHttpStatusCode(this CaptchaCheckResult result)
        {
            return result.Status == CaptchaCheckStatus.Unavailable
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status403Forbidden;
        }

        /// <summary>
        /// Adds the X-Captcha-Result header, so edges and monitoring see the reason without reading the body.
        /// </summary>
        public static void AddCaptchaResultHeader(this HttpResponse response, CaptchaCheckResult result)
        {
            var value = result?.ResultHeaderValue;
            if (response != null && value != null && !response.HasStarted)
            {
                response.Headers[CaptchaConstants.ResultHeaderName] = value;
            }
        }

        /// <summary>
        /// A refusal as RFC 9457 problem details: 403 (required, invalid) or 503 (unavailable), with the code and what the client needs to show the widget.
        /// </summary>
        public static ObjectResult ToProblemResult(this CaptchaCheckResult result)
        {
            var status = result.GetHttpStatusCode();
            var problem = new ProblemDetails
            {
                Status = status,
                Title = result.Status switch
                {
                    CaptchaCheckStatus.Required => "Captcha is required",
                    CaptchaCheckStatus.Invalid => "Captcha is invalid",
                    _ => "Captcha check is unavailable",
                },
                Detail = result.Message,
            };
            problem.Extensions["code"] = result.ErrorCode;
            problem.Extensions["captcha"] = ToChallenge(result);

            return new ObjectResult(problem)
            {
                StatusCode = status,
                ContentTypes = { "application/problem+json" },
            };
        }

        /// <summary>
        /// What a client needs to show the provider's widget: provider, site key and action.
        /// </summary>
        public static CaptchaChallenge ToChallenge(this CaptchaCheckResult result)
        {
            return new CaptchaChallenge
            {
                Code = result.ErrorCode,
                Provider = result.Provider,
                SiteKey = result.SiteKey,
                Action = result.Action,
            };
        }
    }
}
