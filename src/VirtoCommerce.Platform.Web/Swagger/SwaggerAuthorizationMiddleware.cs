using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Web.Swagger;

public class SwaggerAuthorizationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAuthorizationPolicyProvider policyProvider, IAuthorizationService authorizationService)
    {
        // Not StartsWithSegments: the Swagger UI middleware also answers paths that merely begin with the prefix
        if (context.Request.Path.Value?.StartsWithIgnoreCase("/" + SwaggerServiceCollectionExtensions.RoutePrefix) != true)
        {
            await next(context);
            return;
        }

        // The same policy as DeveloperToolsController
        var policy = await AuthorizationPolicy.CombineAsync(policyProvider,
        [
            new AuthorizeAttribute(),
            new AuthorizeAttribute(PlatformConstants.Security.Permissions.DeveloperToolsAccess),
        ]);

        var result = await authorizationService.AuthorizeAsync(context.User, policy);

        if (result.Succeeded)
        {
            context.Response.Headers.CacheControl = "no-store";
            await next(context);
        }
        else if (context.User.Identity?.IsAuthenticated == true)
        {
            await context.ForbidAsync();
        }
        else
        {
            await context.ChallengeAsync();
        }
    }
}
