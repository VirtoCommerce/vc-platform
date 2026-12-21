using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;
using VirtoCommerce.Platform.Web.Security;

namespace VirtoCommerce.Platform.Web.Middleware;

/// <summary>
/// Adds "X-Content-Type-Options: nosniff" and "Content-Security-Policy: sandbox" to static files served from folders
/// that hold uploaded content. A document opened from there runs no script and gets an opaque origin; images, styles,
/// fonts and downloads are not affected.
/// </summary>
public class StaticContentSecurityHeaders
{
    public static IReadOnlyList<string> DefaultSandboxPaths { get; } = ["/cms-content", "/assets"];

    private static readonly char[] _pathSeparators = ['/', '\\'];

    private readonly PathString[] _sandboxPaths;
    private readonly string[] _sandboxFolders;

    public StaticContentSecurityHeaders(IEnumerable<string> sandboxPaths)
        : this(sandboxPaths, webRootPath: null)
    {
    }

    /// <param name="sandboxPaths">Request paths of the folders; null for <see cref="DefaultSandboxPaths"/>.</param>
    /// <param name="webRootPath">The folder static files are served from. With it, a file is matched by where it lies on disk,
    /// whatever form of the request path served it.</param>
    public StaticContentSecurityHeaders(IEnumerable<string> sandboxPaths, string webRootPath)
    {
        _sandboxPaths = (sandboxPaths ?? DefaultSandboxPaths)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => new PathString(NormalizePath(x)))
            .ToArray();

        _sandboxFolders = string.IsNullOrEmpty(webRootPath)
            ? []
            : _sandboxPaths
                .Select(x => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(webRootPath, x.Value!.TrimStart('/')))) + Path.DirectorySeparatorChar)
                .ToArray();
    }

    public void OnPrepareResponse(StaticFileResponseContext context)
    {
        if (!IsSandboxed(context))
        {
            return;
        }

        // The platform's security headers policy writes the Content-Security-Policy when the response starts:
        // it adds the sandbox directive to that policy. The headers below stand when that middleware is not used.
        context.Context.SandboxDocument();

        var headers = context.Context.Response.Headers;
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.ContentSecurityPolicy] = "sandbox";
    }

    private bool IsSandboxed(StaticFileResponseContext context)
    {
        // The file served decides, not the spelling of the request path: "//cms-content/..." serves the same file
        var physicalPath = context.File?.PhysicalPath;
        if (!string.IsNullOrEmpty(physicalPath) && _sandboxFolders.Length > 0)
        {
            var fullPath = Path.GetFullPath(physicalPath);
            if (_sandboxFolders.Any(x => fullPath.StartsWith(x, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        // Files without a physical path: the request path with empty segments removed
        var requestPath = new PathString(NormalizePath(context.Context.Request.Path.Value));

        return _sandboxPaths.Any(x => requestPath.StartsWithSegments(x, StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizePath(string path)
    {
        return "/" + string.Join('/', (path ?? string.Empty).Split(_pathSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }
}
