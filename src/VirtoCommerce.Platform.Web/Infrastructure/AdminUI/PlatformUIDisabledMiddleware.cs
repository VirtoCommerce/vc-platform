using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Modularity;

namespace VirtoCommerce.Platform.Web.Infrastructure.AdminUI;

/// <summary>
/// While <see cref="PlatformUIOptions.Enable"/> is false, the instance answers machines only:
/// <list type="bullet">
/// <item>the root of an installed app (<c>/apps/{appId}</c>, with or without the trailing slash) is handled as the site root;</item>
/// <item>everything else under <c>/apps/</c> is 404, but for the site's own routes under the mount of an
/// <see cref="AdminUIHosting.Endpoint"/> admin UI (<c>/apps/platform/api/...</c>, see <see cref="AdminUIMiddleware"/>);</item>
/// <item>of the files of a module (<c>/modules/$(ModuleName)/...</c>), those a UI of this instance is made of are 404. Other sites
/// and API clients load the rest from the platform's address: logos, import templates, GraphiQL, plugins of a storefront.</item>
/// </list>
/// </summary>
/// <remarks>
/// Runs ahead of module hooks and static files, and not where the platform serves these files, because modules also serve
/// files of their own under <c>/apps/</c>.
/// </remarks>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IModuleService moduleService, IOptionsMonitor<PlatformUIOptions> options)
{
    // The bundle and the templates a module adds to the AngularJS admin
    private static readonly string[][] _angularJsFolders = [["dist"], ["Scripts"]];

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
            (path.StartsWithSegments("/modules") && IsModuleUIFile(path.Value));
    }

    private bool IsModuleUIFile(string path)
    {
        var segments = SplitPath(path);

        // The server resolves ".." between '/', so one that is left came with a '\'
        if (segments.Contains(".."))
        {
            return true;
        }

        // "modules", "$(ModuleName)", and the path in the module
        var names = GetFolderNames(segments);

        return names.Length > 2 && GetUIFolders(names[1]).Any(x => IsInFolder(names[2..], x));
    }

    private IEnumerable<string[]> GetUIFolders(string moduleFolder)
    {
        foreach (var folder in _angularJsFolders)
        {
            yield return folder;
        }

        foreach (var module in moduleService.GetInstalledModules())
        {
            var isRequestedModule = moduleFolder.EqualsIgnoreCase($"$({module.ModuleName})");

            foreach (var app in module.Apps)
            {
                // The files served at /apps/{appId}/
                if (isRequestedModule)
                {
                    var contentFolder = string.IsNullOrEmpty(app.ContentPath) ? $"Content/{app.Id}" : app.ContentPath;
                    yield return GetFolderNames(SplitPath(contentFolder));
                }

                // Any module can ship a plugin for an admin UI
                if (app.AdminUI is not null)
                {
                    var pluginsFolder = string.IsNullOrWhiteSpace(app.PluginsDiscoveryFolder) ? "plugins" : app.PluginsDiscoveryFolder;
                    yield return GetFolderNames(SplitPath($"{pluginsFolder}/{app.Id}"));
                }
            }
        }
    }

    private static bool IsInFolder(string[] path, string[] folder)
    {
        return path.Take(folder.Length).SequenceEqual(folder, StringComparer.OrdinalIgnoreCase);
    }

    // On Windows '\' is a separator as well
    private static string[] SplitPath(string path)
    {
        return path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
    }

    // On Windows a name loses its trailing dots and spaces, so "dist./app.js" leads to "dist/app.js"
    private static string[] GetFolderNames(string[] segments)
    {
        return segments.Select(x => x.TrimEnd('.', ' ')).Where(x => x.Length > 0).ToArray();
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
