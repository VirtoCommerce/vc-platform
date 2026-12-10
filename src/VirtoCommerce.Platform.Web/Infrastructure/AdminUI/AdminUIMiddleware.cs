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
/// While <see cref="PlatformUIOptions.Enable"/> is false, the root of any admin UI (<c>/apps/{appId}</c> with or without the
/// trailing slash) is handled as the site root, so it shows what <c>/</c> shows: the platform's own page with 200, unless a
/// module maps its own page at <c>/</c>. Below the root of an <see cref="AdminUIHosting.App"/> admin UI everything answers
/// 404, as its static files are served by middleware after this one and do not check the flag. Below the root of an
/// <see cref="AdminUIHosting.Endpoint"/> admin UI the request goes on as when the admin UI is on: those paths are the site's
/// own routes (<c>/apps/platform/api/...</c> is <c>/api/...</c>), reachable at the root anyway.
/// </summary>
public class AdminUIMiddleware(RequestDelegate next, IAdminUIAppService adminUIAppService, IOptionsMonitor<PlatformUIOptions> options)
{
    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;

        foreach (var adminUI in adminUIAppService.GetAdminUIs())
        {
            if (TryHandleAdminUIPath(context, adminUI, out var handled))
            {
                return handled;
            }
        }

        if (IsRoot(request.Path))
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

    private bool TryHandleAdminUIPath(HttpContext context, AdminUIApp adminUI, out Task handled)
    {
        handled = null;

        if (!context.Request.Path.StartsWithSegments(adminUI.Path, out var remaining))
        {
            return false;
        }

        if (!options.CurrentValue.Enable)
        {
            if (IsRoot(remaining))
            {
                // The root of the mount answers like the site root: the platform's own page, 200, no redirect
                handled = InvokeMountedAsync(context, "/", appId: null, mountPath: null);
                return true;
            }

            if (adminUI.Hosting == AdminUIHosting.App)
            {
                // The app's static files are served by middleware after this one, which does not check the flag
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                handled = Task.CompletedTask;
                return true;
            }
        }

        if (adminUI.Hosting != AdminUIHosting.Endpoint)
        {
            return false;
        }

        if (!remaining.HasValue)
        {
            // Relative URLs of the page resolve against /apps/{appId}/ only with the trailing slash.
            // The Location is relative ("platform/", resolved against /apps/platform) and built from the
            // manifest's app id only: nothing from the request (path casing, query, forwarded prefix) goes in it.
            context.Response.Redirect($"{adminUI.Id}/");
            handled = Task.CompletedTask;
            return true;
        }

        handled = InvokeMountedAsync(context, remaining, adminUI.Id, adminUI.Path);
        return true;
    }

    private static bool IsRoot(PathString path) => !path.HasValue || path == "/";

    // The original path is restored afterwards, so request telemetry records the address that came in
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
