using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;

namespace VirtoCommerce.Platform.Web.Infrastructure.AdminUI;

/// <summary>
/// Decides which admin UI answers a request, before static files and routing:
/// <list type="bullet">
/// <item>A request under <c>/apps/{appId}/</c> of an <see cref="AdminUIHosting.Endpoint"/> admin UI is handled as if it came
/// to the site root (<c>/apps/platform/api/...</c> as <c>/api/...</c>), so the UI's page and every URL relative to it work
/// there too. The path base is left alone, so cookies, token issuers and generated URLs stay those of the site root;
/// <see cref="AdminUIRequestFeature.MountPath"/> tells the page where it is.</item>
/// <item><c>/</c> goes to the root admin UI: an <see cref="AdminUIHosting.App"/> one gets <c>/apps/{appId}/</c> (its index page,
/// the address stays <c>/</c>); for an <see cref="AdminUIHosting.Endpoint"/> one, or none, <see cref="AdminUIMatcherPolicy"/>
/// picks the page.</item>
/// </list>
/// While <see cref="PlatformUIOptions.Enable"/> is false, the path of any admin UI itself (<c>/apps/{appId}</c> with or
/// without the trailing slash) is handled as the site root, which shows the platform's own page with 200, and everything
/// below it answers 404, whatever hosts it: the static files of an <see cref="AdminUIHosting.App"/> one are served by
/// middleware after this one, and the modules do not all check the flag themselves.
/// </summary>
public class AdminUIMiddleware(RequestDelegate next, IAdminUIAppService adminUIAppService, IOptionsMonitor<PlatformUIOptions> options)
{
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;

        foreach (var adminUI in adminUIAppService.GetAdminUIs())
        {
            if (!options.CurrentValue.Enable && request.Path.StartsWithSegments(adminUI.Path, out var offRemaining))
            {
                if (!offRemaining.HasValue || offRemaining == "/")
                {
                    // The root of the mount answers like the site root: the platform's own page, 200, no redirect.
                    return InvokeDisabledMountRootAsync(context);
                }

                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            if (adminUI.Hosting == AdminUIHosting.Endpoint &&
                request.Path.StartsWithSegments(adminUI.Path, out _, out var remaining))
            {
                if (!remaining.HasValue)
                {
                    // Relative URLs of the page resolve against /apps/{appId}/ only with the trailing slash.
                    // The Location is relative ("platform/", resolved against /apps/platform) and built from the
                    // manifest's app id only: nothing from the request (path casing, query, forwarded prefix) goes in it.
                    context.Response.Redirect($"{adminUI.Id}/");
                    return Task.CompletedTask;
                }

                return InvokeMountedAsync(context, remaining, adminUI.Id, adminUI.Path);
            }
        }

        if (request.Path == "/" || !request.Path.HasValue)
        {
            var root = adminUIAppService.GetRootAdminUI();

            if (root?.Hosting == AdminUIHosting.App)
            {
                request.Path = new PathString($"{root.Path}/");
            }
            else
            {
                context.Features.Set(new AdminUIRequestFeature(root?.Id, mountPath: null));
            }
        }

        return next(context);
    }

    // The original path is restored afterwards, so request telemetry records /apps/{appId}/ and not /
    private async Task InvokeDisabledMountRootAsync(HttpContext context)
    {
        var request = context.Request;
        var originalPath = request.Path;

        request.Path = "/";
        context.Features.Set(new AdminUIRequestFeature(null, mountPath: null));

        try
        {
            await next(context);
        }
        finally
        {
            request.Path = originalPath;
        }
    }

    private async Task InvokeMountedAsync(HttpContext context, PathString remaining, string appId, string mountPath)
    {
        var request = context.Request;
        var originalPath = request.Path;

        request.Path = remaining;
        context.Features.Set(new AdminUIRequestFeature(appId, mountPath));

        try
        {
            await next(context);
        }
        finally
        {
            request.Path = originalPath;
        }
    }
}
