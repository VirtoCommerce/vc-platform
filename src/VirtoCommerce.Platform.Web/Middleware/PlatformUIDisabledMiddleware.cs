using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Web.Middleware;

/// <summary>
/// While <see cref="PlatformUIOptions.Enable"/> is false, answers 404 to requests for the files of the admin UI and of what modules
/// add to it. Apps (<c>/apps/{appId}/</c>) are not affected: on this platform line each of them is a standalone UI with users of its own.
/// </summary>
public class PlatformUIDisabledMiddleware(RequestDelegate next, IOptionsMonitor<PlatformUIOptions> options)
{
    private const string ModulesFolder = "modules";

    private static readonly HashSet<string> _uiFolders = new(StringComparer.OrdinalIgnoreCase)
    {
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

    private static readonly string[][] _angularJsFolders = [["dist"], ["Scripts"]];

    public Task InvokeAsync(HttpContext context)
    {
        if (!IsUIPath(context.Request.Path) || options.CurrentValue.Enable)
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;

        return Task.CompletedTask;
    }

    private static bool IsUIPath(PathString path)
    {
        var segments = SplitPath(path.Value ?? string.Empty);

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

    private static bool IsModuleUIFile(string[] names)
    {
        return names is [_, var moduleFolder, .. var pathInModule] &&
            moduleFolder.StartsWith("$(", StringComparison.Ordinal) &&
            _angularJsFolders.Any(x => IsInFolder(pathInModule, x));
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
}
