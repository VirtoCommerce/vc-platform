using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace VirtoCommerce.Platform.Web.Middleware;

/// <summary>
/// Adds "X-Content-Type-Options: nosniff" and "Content-Security-Policy: sandbox" to static files served from folders
/// that hold uploaded content. A document opened from there runs no script and gets an opaque origin; images, styles,
/// fonts and downloads are not affected.
/// </summary>
public class StaticContentSecurityHeaders
{
    public static IReadOnlyList<string> DefaultSandboxPaths { get; } = ["/cms-content", "/assets"];

    private readonly PathString[] _sandboxPaths;

    public StaticContentSecurityHeaders(IEnumerable<string> sandboxPaths)
    {
        _sandboxPaths = (sandboxPaths ?? DefaultSandboxPaths)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => new PathString("/" + x.Trim().Trim('/')))
            .ToArray();
    }

    public void OnPrepareResponse(StaticFileResponseContext context)
    {
        var request = context.Context.Request;
        if (!_sandboxPaths.Any(x => request.Path.StartsWithSegments(x, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var headers = context.Context.Response.Headers;
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.ContentSecurityPolicy] = "sandbox";
    }
}
