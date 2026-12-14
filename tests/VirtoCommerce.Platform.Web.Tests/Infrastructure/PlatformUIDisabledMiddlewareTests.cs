using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Web.Infrastructure.AdminUI;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Infrastructure;

/// <summary>
/// What <see cref="PlatformUIDisabledMiddleware"/> lets through. Everything behind it is one endpoint that answers 200 with
/// the path it got, so a 404 can only come from the middleware, whichever component would have served the file.
/// </summary>
public class PlatformUIDisabledMiddlewareTests
{
    private const string AngularJsModule = """
        <module><id>VirtoCommerce.AdminAngularJs</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="platform"><title>Commerce Manager</title><adminUI priority="100" hosting="Endpoint" /></app></apps>
        </module>
        """;

    private const string AdminShellModule = """
        <module><id>VirtoCommerce.AdminShell</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="admin-shell"><title>Admin Shell</title><adminUI priority="50" /></app></apps>
        </module>
        """;

    private const string ImportModule = """
        <module><id>VirtoCommerce.Import</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="import-app"><title>Import</title></app></apps>
        </module>
        """;

    private const string XFrontendModule = """
        <module><id>VirtoCommerce.XFrontend</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="vc-frontend"><title>Frontend</title><placement>Hidden</placement><pluginsDiscoveryFolder>plugins</pluginsDiscoveryFolder></app></apps>
        </module>
        """;

    [Theory]
    [InlineData("/apps/admin-shell")]
    [InlineData("/apps/admin-shell/")]
    [InlineData("/APPS/Admin-Shell/")]
    [InlineData("/apps/platform")]
    [InlineData("/apps/platform/")]
    public async Task Get_UIDisabled_RootOfAnAdminUIIsHandledAsTheSiteRoot(string url)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be("/");
    }

    [Theory]
    [InlineData("/apps", "/apps")]
    [InlineData("/apps/", "/apps/")]
    [InlineData("/apps/no-such-app/", "/apps/no-such-app/")]
    [InlineData("/apps/import-app", "/apps/import-app")]
    [InlineData("/apps/import-app/", "/apps/import-app/")]
    [InlineData("/Apps/Import-App/assets/app.js", "/Apps/Import-App/assets/app.js")]
    [InlineData("/apps/vc-frontend/", "/apps/vc-frontend/")]
    [InlineData("/apps/platform/apps/import-app/app.js", "/apps/import-app/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content/import-app/index.html", "/modules/$(VirtoCommerce.Import)/Content/import-app/index.html")]
    public async Task Get_UIDisabled_StandaloneAppIsServedAsWithTheUIOn(string url, string expectedPath)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("/apps/admin-shell/index.html")]
    [InlineData("/Apps/Admin-Shell/assets/app.js")]
    [InlineData("/apps//admin-shell/index.html")]
    [InlineData("/apps/admin-shell./index.html")]
    [InlineData("/apps/import-app/..%5Cadmin-shell/index.html")]
    [InlineData("/apps/admin-shell/api/ping")]
    [InlineData("/apps/platform/apps/admin-shell/index.html")]
    [InlineData("/apps/platform/apps/platform/api/ping")]
    [InlineData("/apps/platform/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/DIST/style.css")]
    [InlineData("/modules/$(VirtoCommerce.Import)//dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist./app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist%20/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/x%5C..%5Cdist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Scripts/blades/import.tpl.html")]
    [InlineData("/modules/$(VirtoCommerce.AdminShell)/Content/admin-shell/index.html")]
    [InlineData("/modules/$(VirtoCommerce.AdminShell)/Content%5Cadmin-shell/index.html")]
    [InlineData("/modules//$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/admin-shell/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/platform/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/vc-frontend/..%5C..%5Cdist/app.js")]
    public async Task Get_UIDisabled_UIFileIsNotFound(string url)
    {
        using var host = await CreateHostAsync(enable: false);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/", "/")]
    [InlineData("/api/ping", "/api/ping")]
    [InlineData("/api/apps/vc-frontend/manifest", "/api/apps/vc-frontend/manifest")]
    [InlineData("/api/platform/modules", "/api/platform/modules")]
    [InlineData("/health", "/health")]
    [InlineData("/swagger/index.html", "/swagger/index.html")]
    [InlineData("/apps/platform/api/ping", "/api/ping")]
    [InlineData("/apps/platform/health", "/health")]
    [InlineData("/apps-of-mine/x", "/apps-of-mine/x")]
    [InlineData("/modules-of-mine/x", "/modules-of-mine/x")]
    public async Task Get_UIDisabled_MachineRequestIsServed(string url, string expectedPath)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("/modules/reports/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)")]
    [InlineData("/Modules/$(VirtoCommerce.Import)/Content/logo.png")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content/import-app-samples/products.csv")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/distribution/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Other)/Content/import-app/index.html")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/import-app/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/vc-frontend/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/no-such-app/remoteEntry.js")]
    public async Task Get_UIDisabled_OtherModuleFileIsServed(string url)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be(url);
    }

    [Theory]
    [InlineData(true, "Failed to start")]
    [InlineData(false, null)]
    public async Task Get_UIDisabled_FilesOfAModuleThatFailedOrWasUpdatedAreNotFound(bool isInstalled, string error)
    {
        // The files of both stay mounted until the platform restarts
        using var host = await CreateHostAsync(enable: false, changeModules: modules =>
            ChangeModule(modules, "VirtoCommerce.AdminShell", isInstalled, error));

        (await GetStatusCodeAsync(host, "/modules/$(VirtoCommerce.AdminShell)/Content/admin-shell/index.html")).Should().Be(HttpStatusCode.NotFound);
        (await GetAsync(host, "/apps/admin-shell/")).Should().Be("/");
    }

    [Fact]
    public async Task Get_UIDisabled_FilesOfAnEndpointAdminUIThatFailedAreNotFound()
    {
        using var host = await CreateHostAsync(enable: false, changeModules: modules =>
            ChangeModule(modules, "VirtoCommerce.AdminAngularJs", isInstalled: true, "Failed to start"));

        (await GetStatusCodeAsync(host, "/apps/platform/dist/app.js")).Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_UIDisabled_ApiUnderTheMountOfAnEndpointAdminUIThatWasUpdatedIsServed()
    {
        List<ManifestModuleInfo> modules = null;
        using var host = await CreateHostAsync(enable: false, changeModules: x => modules = x);
        (await GetAsync(host, "/apps/platform/api/ping")).Should().Be("/api/ping");

        ChangeModule(modules, "VirtoCommerce.AdminAngularJs", isInstalled: false, error: null);

        (await GetAsync(host, "/apps/platform/api/ping")).Should().Be("/api/ping");
    }

    [Theory]
    [InlineData("", "Content/my-app")]
    [InlineData("<contentPath></contentPath>", "Content/my-app")]
    [InlineData("<contentPath>Content/wwwroot</contentPath>", "Content/wwwroot")]
    [InlineData("<contentPath>.\\Content\\wwwroot\\</contentPath>", "Content/wwwroot")]
    public async Task Get_UIDisabled_OnlyTheFolderAnAdminUIIsServedFromIsClosed(string contentPathElement, string closedFolder)
    {
        var manifest = $"""
            <module><id>X</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
              <apps><app id="my-app">{contentPathElement}<adminUI priority="1" /></app></apps>
            </module>
            """;
        using var host = await CreateHostAsync(enable: false, manifests: [manifest]);

        foreach (var folder in new[] { "Content/my-app", "Content/wwwroot" })
        {
            var expectedStatusCode = folder == closedFolder ? HttpStatusCode.NotFound : HttpStatusCode.OK;

            (await GetStatusCodeAsync(host, $"/modules/$(X)/{folder}/index.html")).Should().Be(expectedStatusCode, folder);
        }
    }

    [Theory]
    [InlineData("/apps/platform/modules/$(VirtoCommerce.Import)/Content/logo.png", "/modules/$(VirtoCommerce.Import)/Content/logo.png")]
    [InlineData("/apps/platform/modules/$(VirtoCommerce.Import)/plugins/vc-frontend/remoteEntry.js", "/modules/$(VirtoCommerce.Import)/plugins/vc-frontend/remoteEntry.js")]
    public async Task Get_UIDisabled_OtherModuleFileIsServedUnderAnEndpointAdminUIMount(string url, string expectedPath)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be(expectedPath);
    }

    [Theory]
    [InlineData("", "plugins")]
    [InlineData("<pluginsDiscoveryFolder></pluginsDiscoveryFolder>", "plugins")]
    [InlineData("<pluginsDiscoveryFolder>/ui/plugins/</pluginsDiscoveryFolder>", "ui/plugins")]
    public async Task Get_UIDisabled_OnlyThePluginFolderOfAnAdminUIIsClosed(string folderElement, string closedFolder)
    {
        var manifest = $"""
            <module><id>X</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
              <apps><app id="my-admin">{folderElement}<adminUI priority="1" /></app></apps>
            </module>
            """;
        using var host = await CreateHostAsync(enable: false, manifests: [manifest]);

        foreach (var folder in new[] { "plugins", "ui/plugins" })
        {
            var expectedStatusCode = folder == closedFolder ? HttpStatusCode.NotFound : HttpStatusCode.OK;

            (await GetStatusCodeAsync(host, $"/modules/$(VirtoCommerce.Import)/{folder}/my-admin/remoteEntry.js")).Should().Be(expectedStatusCode, folder);
            (await GetStatusCodeAsync(host, $"/modules/$(VirtoCommerce.Import)/{folder}/my-admin-2/remoteEntry.js")).Should().Be(HttpStatusCode.OK, folder);
        }
    }

    [Theory]
    [InlineData("/apps/import-app/", "/apps/import-app/")]
    [InlineData("/apps/import-app/app.js", "/apps/import-app/app.js")]
    [InlineData("/apps/platform/apps/import-app/app.js", "/apps/import-app/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist/app.js", "/modules/$(VirtoCommerce.Import)/dist/app.js")]
    public async Task Get_UIEnabled_UIFileIsServed(string url, string expectedPath)
    {
        using var host = await CreateHostAsync(enable: true);

        (await GetAsync(host, url)).Should().Be(expectedPath);
    }

    [Fact]
    public async Task Get_UIDisabledAtRuntime_FollowsTheCurrentValue()
    {
        var current = new PlatformUIOptions { Enable = true };
        using var host = await CreateHostAsync(() => current);
        using var client = host.GetTestClient();
        const string url = "/modules/$(VirtoCommerce.Import)/dist/app.js";

        (await GetAsync(host, url)).Should().Be(url);

        current = new PlatformUIOptions { Enable = false };
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/apps/admin-shell/")]
    [InlineData("/apps/platform/")]
    public async Task Get_UIDisabled_RootOfAnAdminUIKeepsItsOriginalPathForTheOuterMiddleware(string url)
    {
        var pathsAfterRequest = new List<string>();
        using var host = await CreateHostAsync(enable: false, pathsAfterRequest: pathsAfterRequest);

        await GetAsync(host, url);

        pathsAfterRequest.Should().Equal(url);
    }

    private static void ChangeModule(List<ManifestModuleInfo> modules, string moduleId, bool isInstalled, string error)
    {
        var module = modules.First(x => x.Id == moduleId);
        module.IsInstalled = isInstalled;

        if (error != null)
        {
            module.Errors.Add(error);
        }
    }

    private static async Task<HttpStatusCode> GetStatusCodeAsync(IHost host, string url)
    {
        using var client = host.GetTestClient();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        return response.StatusCode;
    }

    private static async Task<string> GetAsync(IHost host, string url)
    {
        using var client = host.GetTestClient();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK, url);

        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static Task<IHost> CreateHostAsync(bool enable, IEnumerable<string> manifests = null, List<string> pathsAfterRequest = null, Action<List<ManifestModuleInfo>> changeModules = null)
    {
        return CreateHostAsync(() => new PlatformUIOptions { Enable = enable }, manifests, pathsAfterRequest, changeModules);
    }

    private static Task<IHost> CreateHostAsync(Func<PlatformUIOptions> getOptions, IEnumerable<string> manifests = null, List<string> pathsAfterRequest = null, Action<List<ManifestModuleInfo>> changeModules = null)
    {
        var modules = (manifests ?? [AngularJsModule, AdminShellModule, ImportModule, XFrontendModule])
            .Select(xml => new ManifestModuleInfo().LoadFromManifest(ManifestReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)))))
            .ToList();

        modules.ForEach(x => x.IsInstalled = true);
        changeModules?.Invoke(modules);

        // As in ModuleBootstrapper
        var moduleService = new Mock<IModuleService>();
        moduleService.Setup(x => x.GetModules()).Returns(modules);
        moduleService.Setup(x => x.GetInstalledModules()).Returns(() => modules.Where(x => x.IsInstalled && x.Errors.Count == 0).ToList());

        var options = new Mock<IOptionsMonitor<PlatformUIOptions>>();
        options.Setup(x => x.CurrentValue).Returns(getOptions);

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddSingleton(moduleService.Object);
                    services.AddSingleton(options.Object);
                    services.AddSingleton<IAdminUIAppService>(new AdminUIAppService(moduleService.Object, options.Object, NullLogger<AdminUIAppService>.Instance));
                })
                .Configure(app =>
                {
                    if (pathsAfterRequest != null)
                    {
                        // Stands in for what sits ahead of the middleware, such as request telemetry
                        app.Use(async (context, next) =>
                        {
                            await next();
                            pathsAfterRequest.Add(context.Request.Path);
                        });
                    }

                    // The order of Startup.Configure
                    app.UseMiddleware<PlatformUIDisabledMiddleware>();
                    app.UseMiddleware<AdminUIMiddleware>();

                    app.Run(context => context.Response.WriteAsync(context.Request.Path));
                }))
            .StartAsync();
    }
}
