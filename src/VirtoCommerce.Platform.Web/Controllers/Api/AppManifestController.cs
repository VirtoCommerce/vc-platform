using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Modules;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.Platform.Web.Model.Modularity;

namespace VirtoCommerce.Platform.Web.Controllers.Api;

/// <summary>
/// Backoffice modularity manifest endpoint. Returns the topologically
/// ordered, permission-filtered plugin set for a host app
/// (legacy AngularJS, VC-Shell, or any custom standalone SPA).
///
/// See <c>docs/developer-guide/backoffice-modularity-framework.md</c> for the
/// full architecture, plugin authoring guide, and migration plan.
/// </summary>
[ApiController]
public class AppManifestController : ControllerBase
{
    private readonly IAppManifestService _service;
    private readonly bool _isDevelopment;

    public AppManifestController(IAppManifestService service, IHostEnvironment hostEnvironment)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        _isDevelopment = hostEnvironment.IsDevelopment();
    }

    /// <summary>
    /// Returns the host app's plugin manifest.
    /// <para>
    /// In production: cacheable — responds 304 on matching
    /// <c>If-None-Match</c>. The descriptor is built and hashed once at the
    /// service layer (<see cref="IAppManifestService"/>) and cached for the
    /// process lifetime, so 304 cache-hits short-circuit without touching the
    /// filesystem.
    /// </para>
    /// <para>
    /// In Development: <c>Cache-Control: no-store</c> is emitted and the 304
    /// fast path is skipped — every request returns 200 with a freshly built
    /// body. This makes <c>yarn build</c> in a plugin folder visible on the
    /// next page reload without restarting the platform.
    /// </para>
    /// <para>
    /// The endpoint stays open to anonymous callers, because host apps load their plugins before sign-in.
    /// A host app that declares a permission answers 401 to anonymous callers and 403 to callers without it.
    /// Callers that are not signed-in back-office users get the manifest with empty version strings.
    /// </para>
    /// </summary>
    [HttpGet("api/apps/{appId}/manifest")]
    [AllowAnonymous]
    public async Task<ActionResult<AppManifestResponse>> GetManifest(string appId)
    {
        var descriptor = _service.GetManifest(appId);

        if (descriptor == null)
        {
            return NotFound();
        }

        var isBackOfficeUser = await IsBackOfficeUserAsync();

        var accessDenied = await CheckAppPermissionAsync(descriptor.AppPermission, isBackOfficeUser);
        if (accessDenied != null)
        {
            return accessDenied;
        }

        // The service computed `descriptor.Hash` during build (covers AppId,
        // Version, the ordered Plugins list with per-file mtime hashes,
        // federation remote coordinates, permission, and declared contributions) — wrap it
        // in quotes per RFC 7232 strong-ETag syntax and let HTTP do the
        // conditional GET.
        // the anonymous body differs (no versions), so it gets its own tag
        var etag = isBackOfficeUser ? $"\"{descriptor.Hash}\"" : $"\"{descriptor.Hash}-public\"";
        Response.Headers[HeaderNames.ETag] = etag;

        if (_isDevelopment)
        {
            // Dev: defeat all HTTP caching. The service is also bypassing its
            // in-memory cache (see AppManifestService), so every request is a
            // fresh round-trip and a plugin rebuild is visible on next reload.
            Response.Headers[HeaderNames.CacheControl] = "no-store";
            return Ok(MapToResponse(descriptor, isBackOfficeUser));
        }

        // Production: standard conditional-GET path.
        Response.Headers[HeaderNames.CacheControl] = "private, must-revalidate";

        var requestEtag = Request.Headers[HeaderNames.IfNoneMatch].ToString();
        if (!string.IsNullOrEmpty(requestEtag) && requestEtag == etag)
        {
            // RFC 7232 §4.1: 304 responses SHOULD echo the ETag so
            // proxies can refresh their cached header set without
            // re-fetching the body. (Already set above.)
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(MapToResponse(descriptor, isBackOfficeUser));
    }

    /// <summary>
    /// Force-invalidate the manifest cache for every <c>appId</c>. The next
    /// call to <c>GET /api/apps/{appId}/manifest</c> will rebuild the
    /// descriptor from disk, picking up any plugin changes since the last
    /// build (new module installs, drop-in plugin replacements, plugin
    /// rebuilds).
    /// <para>
    /// In Development this isn't normally needed (the service bypasses its
    /// cache anyway), but the endpoint works in any environment for
    /// operators who want to refresh without restarting the platform.
    /// </para>
    /// </summary>
    [HttpPost("api/apps/manifest/invalidate")]
    [Authorize(PlatformConstants.Security.Permissions.ModuleManage)]
    [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
    public ActionResult InvalidateManifestCache()
    {
        AppManifestCacheRegion.ExpireRegion();
        return NoContent();
    }

    // null when the caller may read the app's manifest, else the 401/403 result
    private async Task<ActionResult> CheckAppPermissionAsync(string appPermission, bool isBackOfficeUser)
    {
        if (string.IsNullOrEmpty(appPermission))
        {
            return null;
        }

        if (User.Identity?.IsAuthenticated != true)
        {
            return Unauthorized();
        }

        if (!isBackOfficeUser || !await HasPermissionAsync(appPermission))
        {
            return Forbid();
        }

        return null;
    }

    private async Task<bool> IsBackOfficeUserAsync()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        // the platform's default policy: a signed-in user that is not a storefront customer
        var policyProvider = HttpContext.RequestServices.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorizationService = HttpContext.RequestServices.GetRequiredService<IAuthorizationService>();
        var defaultPolicy = await policyProvider.GetDefaultPolicyAsync();
        var result = await authorizationService.AuthorizeAsync(User, defaultPolicy);

        return result.Succeeded;
    }

    private async Task<bool> HasPermissionAsync(string permission)
    {
        var authorizationService = HttpContext.RequestServices.GetRequiredService<IAuthorizationService>();
        var result = await authorizationService.AuthorizeAsync(User, null, new PermissionAuthorizationRequirement(permission));

        return result.Succeeded;
    }

    private static AppManifestResponse MapToResponse(AppManifestDescriptor descriptor, bool includeVersions) => new()
    {
        AppId = descriptor.AppId,
        // host app loaders require a version string on every plugin, so callers without access get an empty one
        Version = includeVersions ? descriptor.Version : string.Empty,
        Title = descriptor.Title,
        Plugins = descriptor.Plugins.Select(p => new PluginEntry
        {
            Id = p.Id,
            Version = includeVersions ? p.Version : string.Empty,
            Entry = MapFile(p.Entry),
            ContentFiles = p.ContentFiles.Select(MapFile).ToList(),
            Remote = p.Remote == null ? null : new PluginRemote
            {
                Name = p.Remote.Name,
                Exposed = p.Remote.Exposed,
            },
            // JRaw writes the stored JSON as an object, not a string.
            Contributions = p.Contributions == null ? null : new JRaw(p.Contributions),
        }).ToList(),
    };

    private static ContentFile MapFile(ContentFileDescriptor source) => source == null ? null : new ContentFile
    {
        Type = source.Type,
        Path = source.Path,
        Hash = source.Hash,
    };
}
