using System.Linq;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Swagger;

namespace VirtoCommerce.Platform.Web.Extensions;

public static class EndpointRouteBuilderExtensions
{
    /// <summary>
    /// The page at the site root when no admin UI owns it. The platform itself is API only: admin UI modules
    /// declare themselves in module.manifest (&lt;app&gt; with &lt;adminUI&gt;), and VirtoCommerce:PlatformUI:RootApp
    /// picks the one served at "/". <see cref="Infrastructure.AdminUI.AdminUIMatcherPolicy"/> chooses between this
    /// page and the admin UI pages mapped at "/"; its order (int.MaxValue, the lowest precedence) lets any other
    /// endpoint a module maps at "/" win over it. HEAD is answered too: load balancers probe "/" with it.
    /// <see cref="Infrastructure.AdminUI.AdminUIMiddleware"/> sends the root of every admin UI app mount here too while
    /// <see cref="PlatformUIOptions.Enable"/> is false, so those addresses answer 200 with this page instead of 404 or a redirect,
    /// and as at "/" an endpoint a module maps at "/" wins over this page there too.
    /// The link to the API documentation is shown only when Swagger is enabled.
    /// </summary>
    public static IEndpointConventionBuilder MapPlatformLandingPage(this IEndpointRouteBuilder endpoints)
    {
        return endpoints
            .MapMethods("/", [HttpMethods.Get, HttpMethods.Head], (HttpContext context, IOptionsMonitor<PlatformUIOptions> options, IOptions<SwaggerPlatformOptions> swaggerOptions, IAdminUIAppService adminUIAppService) =>
            {
                var uiOptions = options.CurrentValue;
                var pathBase = WebUtility.HtmlEncode(context.Request.PathBase.ToUriComponent());
                var reason = GetNoAdminUIReason(uiOptions, adminUIAppService);
                var installHint = uiOptions.Enable && !adminUIAppService.GetAdminUIs().Any() ? "<p>To use the back office, install an admin UI module.</p>" : string.Empty;
                var docsLink = swaggerOptions.Value.Enable ? $"<li><a href=\"{pathBase}/docs\">API documentation</a></li>" : string.Empty;

                return Results.Content($$"""
                    <!DOCTYPE html>
                    <html lang="en">
                    <head>
                        <meta charset="utf-8" />
                        <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                        <title>Virto Commerce Platform</title>
                        <style>
                            body { font-family: system-ui, sans-serif; margin: 2rem; color: #262626; }
                        </style>
                    </head>
                    <body>
                        <h1>Virto Commerce Platform</h1>
                        <p>The platform is running. {{reason}}</p>
                        {{installHint}}
                        <ul>
                            {{docsLink}}
                            <li><a href="{{pathBase}}/health">Health</a></li>
                        </ul>
                    </body>
                    </html>
                    """, "text/html; charset=utf-8");
            })
            .WithMetadata(new AdminUIPageAttribute(appId: null))
            .WithOrder(int.MaxValue)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    private static string GetNoAdminUIReason(PlatformUIOptions options, IAdminUIAppService adminUIAppService)
    {
        if (!options.Enable)
        {
            return "The admin UI is turned off on this instance.";
        }

        return adminUIAppService.GetAdminUIs().Any()
            ? "No admin UI is served at the site root of this instance."
            : "No admin UI is installed on this instance.";
    }
}
