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
/// <item>everything else under <c>/apps/</c>, and the files of the admin UI, are 404;</item>
/// <item>of the files of a module (<c>/modules/$(ModuleName)/...</c>), those a UI of this instance is made of are 404. Other sites
/// and API clients load the rest from the platform's address: logos, import templates, GraphiQL, plugins of a storefront.</item>
/// </list>
/// </summary>
/// <remarks>
/// Runs first in the pipeline, and not where the platform serves these files, because modules also serve files of their own
/// under <c>/apps/</c>.
/// </remarks>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IModuleService moduleService, IOptionsMonitor<PlatformUIOptions> options)
{
    private const string AppsFolder = "apps";
    private const string ModulesFolder = "modules";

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

    // The bundle and the templates a module adds to the AngularJS admin
    private static readonly string[][] _angularJsFolders = [["dist"], ["Scripts"]];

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
        // Web root files are found at "//css/..." too
        var segments = SplitPath(path.Value ?? string.Empty);

        // The server resolves ".." between '/', so one that is left came with a '\'
        if (segments.Contains(".."))
        {
            return true;
        }

        var names = GetFolderNames(segments);

        if (names.Length == 0)
        {
            return false;
        }

        return names[0].EqualsIgnoreCase(ModulesFolder)
            ? IsModuleUIFile(names)
            : _uiFolders.Contains(names[0]);
    }

    // "modules", "$(ModuleName)", and the path in the module
    private bool IsModuleUIFile(string[] names)
    {
        return names.Length > 2 && GetUIFolders(names[1]).Any(x => IsInFolder(names[2..], x));
    }

    private IEnumerable<string[]> GetUIFolders(string moduleFolder)
    {
        foreach (var folder in _angularJsFolders)
        {
            yield return folder;
        }

        // The files served at /apps/{appId}/
        var apps = moduleService.GetInstalledModules()
            .Where(x => moduleFolder.EqualsIgnoreCase($"$({x.ModuleName})"))
            .SelectMany(x => x.Apps);

        foreach (var app in apps)
        {
            var contentFolder = string.IsNullOrEmpty(app.ContentPath) ? $"Content/{app.Id}" : app.ContentPath;
            yield return GetFolderNames(SplitPath(contentFolder));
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
