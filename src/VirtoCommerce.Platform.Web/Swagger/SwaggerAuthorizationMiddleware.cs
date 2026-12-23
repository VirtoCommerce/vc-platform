using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Web.Swagger;

public class SwaggerAuthorizationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.Value?.StartsWithIgnoreCase("/" + SwaggerServiceCollectionExtensions.RoutePrefix) != true)
        {
            await next(context);
            return;
        }

        // Set before the check: a shared cache could keep the sign-in redirect and send an authorized user back to signing in
        context.Response.Headers.CacheControl = "no-store";

        // Resolved here, not as InvokeAsync parameters: a request outside the prefix must not resolve every authorization handler
        var policyProvider = context.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorizationService = context.RequestServices.GetRequiredService<IAuthorizationService>();

        // The same policy as DeveloperToolsController
        var policy = await AuthorizationPolicy.CombineAsync(policyProvider,
        [
            new AuthorizeAttribute(),
            new AuthorizeAttribute(PlatformConstants.Security.Permissions.DeveloperToolsAccess),
        ]);

        var result = await authorizationService.AuthorizeAsync(context.User, policy);

        if (result.Succeeded)
        {
            await next(context);
        }
        else if (context.User.Identity?.IsAuthenticated == true)
        {
            await context.ForbidAsync();
        }
        else
        {
            await context.ChallengeAsync();

            // Anything but a page load would follow the redirect and take the sign-in page for the document
            if (context.Response.StatusCode == StatusCodes.Status302Found && !context.Request.Headers.Accept.ToString().ContainsIgnoreCase("text/html"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.Remove(HeaderNames.Location);
            }
        }
    }
}
