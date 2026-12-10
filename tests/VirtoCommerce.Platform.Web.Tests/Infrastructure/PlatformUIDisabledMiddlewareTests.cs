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

    // An app that doesn't declare itself an admin UI
    private const string ImportModule = """
        <module><id>VirtoCommerce.Import</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="import-app"><title>Import</title></app></apps>
        </module>
        """;

    // The host app of the storefront: hidden, as its UI lives outside the platform
    private const string XFrontendModule = """
        <module><id>VirtoCommerce.XFrontend</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="vc-frontend"><title>Frontend</title><placement>Hidden</placement><pluginsDiscoveryFolder>plugins</pluginsDiscoveryFolder></app></apps>
        </module>
        """;

    [Theory]
    [InlineData("/apps/import-app")]
    [InlineData("/apps/import-app/")]
    [InlineData("/APPS/Import-App/")]
    [InlineData("/apps/admin-shell")]
    [InlineData("/apps/admin-shell/")]
    [InlineData("/apps/platform")]
    [InlineData("/apps/platform/")]
    [InlineData("/apps/vc-frontend/")]
    public async Task Get_UIDisabled_RootOfAnAppIsHandledAsTheSiteRoot(string url)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be("/");
    }

    [Theory]
    [InlineData("/apps")]
    [InlineData("/apps/")]
    [InlineData("/apps/no-such-app")]
    [InlineData("/apps/no-such-app/")]
    [InlineData("/apps/import-app/index.html")]
    [InlineData("/Apps/Import-App/assets/app.js")]
    [InlineData("/apps//import-app/index.html")]
    [InlineData("/apps/admin-shell/index.html")]
    [InlineData("/apps/admin-shell/api/ping")]
    [InlineData("/apps/platform/apps/import-app")]
    [InlineData("/apps/platform/apps/import-app/")]
    [InlineData("/apps/platform/apps/import-app/app.js")]
    [InlineData("/apps/platform/apps/platform/api/ping")]
    [InlineData("/apps/platform/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/Modules/$(VirtoCommerce.Import)/Content/logo.png")]
    [InlineData("/modules//$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/admin-shell/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/platform/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/import-app/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/vc-frontend-other/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content/plugins/vc-frontend/remoteEntry.js")]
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
    [InlineData("/modules/$(VirtoCommerce.SalesRep)/plugins/vc-frontend/remoteEntry.js")]
    [InlineData("/Modules/$(VirtoCommerce.SalesRep)/plugins/vc-frontend/assets/style.css")]
    public async Task Get_UIDisabled_PluginOfAHiddenAppIsServed(string url)
    {
        using var host = await CreateHostAsync(enable: false);

        (await GetAsync(host, url)).Should().Be(url);
    }

    [Theory]
    [InlineData("", "/modules/$(X)/plugins/vc-frontend/remoteEntry.js")]
    [InlineData("<pluginsDiscoveryFolder></pluginsDiscoveryFolder>", "/modules/$(X)/plugins/vc-frontend/remoteEntry.js")]
    [InlineData("<pluginsDiscoveryFolder>/ui/plugins/</pluginsDiscoveryFolder>", "/modules/$(X)/ui/plugins/vc-frontend/remoteEntry.js")]
    public async Task Get_UIDisabled_PluginsDiscoveryFolderOfTheHiddenAppIsUsed(string folderElement, string url)
    {
        var manifest = $"""
            <module><id>X</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
              <apps><app id="vc-frontend"><placement>Hidden</placement>{folderElement}</app></apps>
            </module>
            """;
        using var host = await CreateHostAsync(enable: false, manifests: [manifest]);

        (await GetAsync(host, url)).Should().Be(url);
    }

    [Theory]
    [InlineData("<adminUI priority=\"1\" />")]
    [InlineData("<adminUI priority=\"1\" hosting=\"Endpoint\" />")]
    public async Task Get_UIDisabled_PluginOfAHiddenAdminUIIsNotFound(string adminUIElement)
    {
        var manifest = $"""
            <module><id>X</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
              <apps><app id="hidden-admin"><placement>Hidden</placement>{adminUIElement}</app></apps>
            </module>
            """;
        using var host = await CreateHostAsync(enable: false, manifests: [manifest]);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/modules/$(X)/plugins/hidden-admin/remoteEntry.js", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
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
        const string url = "/apps/import-app/app.js";

        (await GetAsync(host, url)).Should().Be(url);

        current = new PlatformUIOptions { Enable = false };
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/apps/import-app/")]
    [InlineData("/apps/platform/")]
    public async Task Get_UIDisabled_RootOfAnAppKeepsItsOriginalPathForTheOuterMiddleware(string url)
    {
        var pathsAfterRequest = new List<string>();
        using var host = await CreateHostAsync(enable: false, pathsAfterRequest: pathsAfterRequest);

        await GetAsync(host, url);

        pathsAfterRequest.Should().Equal(url);
    }

    private static async Task<string> GetAsync(IHost host, string url)
    {
        using var client = host.GetTestClient();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK, url);

        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static Task<IHost> CreateHostAsync(bool enable, IEnumerable<string> manifests = null, List<string> pathsAfterRequest = null)
    {
        return CreateHostAsync(() => new PlatformUIOptions { Enable = enable }, manifests, pathsAfterRequest);
    }

    private static Task<IHost> CreateHostAsync(Func<PlatformUIOptions> getOptions, IEnumerable<string> manifests = null, List<string> pathsAfterRequest = null)
    {
        var modules = (manifests ?? [AngularJsModule, AdminShellModule, ImportModule, XFrontendModule])
            .Select(xml => new ManifestModuleInfo().LoadFromManifest(ManifestReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(xml)))))
            .ToList();

        var moduleService = new Mock<IModuleService>();
        moduleService.Setup(x => x.GetInstalledModules()).Returns(modules);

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
