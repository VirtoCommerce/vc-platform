using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Security.SignInLog;

namespace VirtoCommerce.Platform.Core.Security.Captcha
{
    /// <summary>
    /// Protects an anonymous REST action with a captcha. The installed <see cref="ICaptchaGuard"/> decides whether a token is needed;
    /// without a captcha module the action runs as before. A refusal is 403 (required, invalid) or 503 (provider unavailable) problem details.
    /// </summary>
    /// <example>
    /// <code>
    /// [HttpPost("subscribe")]
    /// [AllowAnonymous]
    /// [CaptchaProtected("newsletter-subscribe", ScopeType = "Store", ScopeParameter = "storeId", SubjectParameter = "email")]
    /// public Task&lt;ActionResult&gt; Subscribe([FromQuery] string storeId, [FromQuery] string email) { ... }
    /// </code>
    /// </example>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
    public sealed class CaptchaProtectedAttribute : Attribute, IAsyncActionFilter
    {
        public CaptchaProtectedAttribute(string operation)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operation);
            Operation = operation;
        }

        public string Operation { get; }

        /// <summary>
        /// The type of the object whose captcha settings apply, for example "Store". Empty for the global settings.
        /// When the type is set and the request names no object, the strictest settings apply.
        /// </summary>
        public string ScopeType { get; set; }

        /// <summary>
        /// The action argument or route value that holds the scope id, for example "storeId" or "command.StoreId".
        /// </summary>
        public string ScopeParameter { get; set; }

        /// <summary>
        /// The action argument or route value that holds the login or e-mail the operation is about.
        /// A property of a body argument is named with a dot, for example "request.UserName".
        /// </summary>
        public string SubjectParameter { get; set; }

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            var guard = context.HttpContext.RequestServices.GetService<ICaptchaGuard>();
            if (guard == null)
            {
                await next();
                return;
            }

            var request = new CaptchaRequest
            {
                Operation = Operation,
                ScopeType = ScopeType,
                ScopeId = GetValue(context, ScopeParameter),
                Subject = GetValue(context, SubjectParameter),
                Token = await context.HttpContext.Request.GetCaptchaTokenAsync(context.HttpContext.RequestAborted),
            };

            var result = await guard.CheckAsync(request, context.HttpContext.RequestAborted);
            if (result.IsRejected)
            {
                context.HttpContext.Response.AddCaptchaResultHeader(result);
                context.HttpContext.SetSignInResult(Operation, result.Status);
                context.Result = result.ToProblemResult();
                return;
            }

            await next();
        }

        private static string GetValue(ActionExecutingContext context, string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            var dot = name.IndexOf('.');
            return dot > 0
                ? GetPropertyValue(context, name[..dot], name[(dot + 1)..])
                : GetSimpleValue(context, name);
        }

        private static string GetPropertyValue(ActionExecutingContext context, string argumentName, string propertyName)
        {
            return context.ActionArguments.TryGetValue(argumentName, out var model) && model != null
                ? model.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)?.GetValue(model)?.ToString()
                : null;
        }

        private static string GetSimpleValue(ActionExecutingContext context, string name)
        {
            if (context.ActionArguments.TryGetValue(name, out var argument) && argument != null)
            {
                return argument.ToString();
            }

            if (context.RouteData.Values.TryGetValue(name, out var routeValue) && routeValue != null)
            {
                return routeValue.ToString();
            }

            var query = context.HttpContext.Request.Query[name].ToString();
            return string.IsNullOrEmpty(query) ? null : query;
        }
    }
}
