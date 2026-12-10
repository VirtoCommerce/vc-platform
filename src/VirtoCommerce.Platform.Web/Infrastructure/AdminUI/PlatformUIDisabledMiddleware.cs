using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;

namespace VirtoCommerce.Platform.Web.Infrastructure.AdminUI;

/// <summary>
/// While <see cref="PlatformUIOptions.Enable"/> is false, the instance answers machines only:
/// <list type="bullet">
/// <item>the root of an installed app (<c>/apps/{appId}</c>, with or without the trailing slash) is handled as the site root;</item>
/// <item>everything else under <c>/apps/</c> and <c>/modules/</c> is 404.</item>
/// </list>
/// Two things under those paths are not UI of this instance and stay available: the site's own routes under the mount of an
/// <see cref="AdminUIHosting.Endpoint"/> admin UI (<c>/apps/platform/api/...</c>, see <see cref="AdminUIMiddleware"/>), and the
/// plugins of <see cref="AppPlacement.Hidden"/> apps that are no admin UI, which a storefront loads from the platform's address.
/// </summary>
/// <remarks>
/// Runs ahead of module hooks and static files, and not where the platform serves these files, because modules also serve
/// files of their own under <c>/apps/</c>.
/// </remarks>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IModuleService moduleService, IOptionsMonitor<PlatformUIOptions> options)
{
    private const string DefaultPluginsDiscoveryFolder = "plugins";

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        if (options.CurrentValue.Enable || !IsUIPath(path))
        {
            return next(context);
        }

        if (TryGetApp(path, out var app, out var remaining))
        {
            if (!remaining.HasValue || remaining == "/")
            {
                return InvokeAtSiteRootAsync(context);
            }

            // AdminUIMiddleware rewrites the path to the remaining part, so that is what has to be no UI
            if (app.AdminUI?.Hosting == AdminUIHosting.Endpoint && !IsUIPath(remaining))
            {
                return next(context);
            }
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;

        return Task.CompletedTask;
    }

    private bool IsUIPath(PathString path)
    {
        return path.StartsWithSegments("/apps") ||
            (path.StartsWithSegments("/modules") && !IsHiddenAppPlugin(path));
    }

    private bool IsHiddenAppPlugin(PathString path)
    {
        // Windows takes '\' for a separator, so "..\" would lead out of the plugin folder
        if (path.Value.Contains('\\'))
        {
            return false;
        }

        // "/modules/$(ModuleName)/{discoveryFolder}/{appId}/..."
        var segments = path.Value.Split('/', 4);

        if (segments.Length < 4)
        {
            return false;
        }

        var pathInModule = new PathString($"/{segments[3]}");

        return GetApps().Any(x =>
            x.Placement == AppPlacement.Hidden &&
            x.AdminUI is null &&
            pathInModule.StartsWithSegments(GetPluginsPath(x)));
    }

    private static PathString GetPluginsPath(ManifestAppInfo app)
    {
        var folder = string.IsNullOrWhiteSpace(app.PluginsDiscoveryFolder)
            ? DefaultPluginsDiscoveryFolder
            : app.PluginsDiscoveryFolder.Replace('\\', '/').Trim('/');

        return new PathString($"/{folder}/{app.Id}");
    }

    private bool TryGetApp(PathString path, out ManifestAppInfo app, out PathString remaining)
    {
        foreach (var candidate in GetApps())
        {
            if (path.StartsWithSegments($"/apps/{candidate.Id}", out remaining))
            {
                app = candidate;
                return true;
            }
        }

        app = null;
        remaining = default;

        return false;
    }

    private IEnumerable<ManifestAppInfo> GetApps()
    {
        return moduleService.GetInstalledModules().SelectMany(x => x.Apps);
    }

    // The original path is restored afterwards, so request telemetry records the address that came in
    private async Task InvokeAtSiteRootAsync(HttpContext context)
    {
        var originalPath = context.Request.Path;
        context.Request.Path = "/";

        try
        {
            await next(context);
        }
        finally
        {
            context.Request.Path = originalPath;
        }
    }
}
