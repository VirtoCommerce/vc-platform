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
/// While <see cref="PlatformUIOptions.Enable"/> is false, answers 404 to requests for UI files and handles the root of an app
/// (<c>/apps/{appId}/</c>) as the site root.
/// </summary>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IModuleService moduleService, IOptionsMonitor<PlatformUIOptions> options)
{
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

        if (segments.Contains(".."))
        {
            return true;
        }

        var names = GetFolderNames(segments);

        return names is [_, var moduleFolder, .. var pathInModule] &&
            moduleFolder.StartsWith("$(", StringComparison.Ordinal) &&
            GetUIFolders(moduleFolder).Any(x => IsInFolder(pathInModule, x));
    }

    private IEnumerable<string[]> GetUIFolders(string moduleFolder)
    {
        foreach (var folder in _angularJsFolders)
        {
            yield return folder;
        }

        foreach (var module in GetModules())
        {
            var isRequestedModule = moduleFolder.EqualsIgnoreCase($"$({module.ModuleName})");

            foreach (var app in module.Apps)
            {
                if (isRequestedModule)
                {
                    // The same folder as in UseModulesAndAppsFiles
                    var contentFolder = string.IsNullOrEmpty(app.ContentPath) ? $"Content/{app.Id}" : app.ContentPath;
                    yield return GetFolderNames(SplitPath(contentFolder));
                }

                if (app.AdminUI is not null)
                {
                    // The same folder as in AppManifestService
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

    // This and GetFolderNames read a path as Windows does: '\' separates too, and a name loses its trailing dots and spaces
    private static string[] SplitPath(string path)
    {
        return path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
    }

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
        return GetModules().SelectMany(x => x.Apps);
    }

    private IEnumerable<ManifestModuleInfo> GetModules()
    {
        return moduleService.GetModules().Where(x => x.IsInstalled);
    }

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
