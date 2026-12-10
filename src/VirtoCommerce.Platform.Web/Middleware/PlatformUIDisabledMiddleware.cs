using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Modularity;

namespace VirtoCommerce.Platform.Web.Middleware;

/// <summary>
/// While <see cref="PlatformUIOptions.Enable"/> is false, the instance answers machines only:
/// <list type="bullet">
/// <item>the root of an installed app (<c>/apps/{appId}</c>, with or without the trailing slash) is handled as the site root;</item>
/// <item>everything else under <c>/apps/</c> and <c>/modules/</c>, and the files of the admin UI, are 404.</item>
/// </list>
/// The plugins of <see cref="AppPlacement.Hidden"/> apps are not UI of this instance and stay available: a storefront loads
/// them from the platform's address.
/// </summary>
/// <remarks>
/// Runs first in the pipeline, and not where the platform serves these files, because modules also serve files of their own
/// under <c>/apps/</c>.
/// </remarks>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IModuleService moduleService, IOptionsMonitor<PlatformUIOptions> options)
{
    private const string AppsFolder = "apps";
    private const string ModulesFolder = "modules";
    private const string DefaultPluginsDiscoveryFolder = "plugins";

    // The admin UI's own folders are listed, and not everything in the web root, because the web root also holds files that
    // are not UI: Swagger's, and the assets of a file system storage
    private static readonly HashSet<string> _uiFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        AppsFolder,
        "$(Platform)",
        "css",
        "dist",
        "images",
        "js",
        "Localizations",
        "scripts",
        "src",
        "vendor",
    };

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;

        if (options.CurrentValue.Enable || !IsUIPath(path))
        {
            return next(context);
        }

        if (IsAppRoot(path))
        {
            return InvokeAtSiteRootAsync(context);
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;

        return Task.CompletedTask;
    }

    private bool IsUIPath(PathString path)
    {
        // Web root files are found at "//css/..." too. On Windows '\' is a separator as well, and a folder name loses its
        // trailing dots and spaces, so "/x\..\css/..." and "/css./..." lead to the same file.
        var segments = (path.Value ?? string.Empty)
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Where(x => x != ".")
            .ToList();

        if (segments.Count == 0)
        {
            return false;
        }

        // The server resolves ".." between '/', so one that is left came with a '\'
        if (segments.Contains(".."))
        {
            return true;
        }

        var folder = segments[0].TrimEnd('.', ' ');

        return folder.EqualsIgnoreCase(ModulesFolder)
            ? !IsHiddenAppPlugin(path)
            : _uiFolders.Contains(folder);
    }

    private bool IsHiddenAppPlugin(PathString path)
    {
        // "/modules/$(ModuleName)/{discoveryFolder}/{appId}/..."
        var segments = path.Value.Split('/', 4);

        if (segments.Length < 4)
        {
            return false;
        }

        var pathInModule = new PathString($"/{segments[3]}");

        return GetApps().Any(x => x.Placement == AppPlacement.Hidden && pathInModule.StartsWithSegments(GetPluginsPath(x)));
    }

    private static PathString GetPluginsPath(ManifestAppInfo app)
    {
        var folder = string.IsNullOrWhiteSpace(app.PluginsDiscoveryFolder)
            ? DefaultPluginsDiscoveryFolder
            : app.PluginsDiscoveryFolder.Replace('\\', '/').Trim('/');

        return new PathString($"/{folder}/{app.Id}");
    }

    private bool IsAppRoot(PathString path)
    {
        return GetApps().Any(x =>
            path.StartsWithSegments($"/{AppsFolder}/{x.Id}", out var remaining) &&
            (!remaining.HasValue || remaining == "/"));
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
