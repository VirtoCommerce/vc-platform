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
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Web.Middleware;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Middleware;

/// <summary>
/// What <see cref="PlatformUIDisabledMiddleware"/> lets through. Everything behind it is one endpoint that answers 200 with
/// the path it got, so a 404 can only come from the middleware, whichever component would have served the file.
/// </summary>
public class PlatformUIDisabledMiddlewareTests
{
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
    [InlineData("/apps/import-app")]
    [InlineData("/apps/import-app/")]
    [InlineData("/APPS/Import-App/")]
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
    [InlineData("/css/themes/main/sass/main.sass")]
    [InlineData("/dist/app.js")]
    [InlineData("/Dist/App.js")]
    [InlineData("http://localhost//dist/app.js")]
    [InlineData("/%5Cdist/app.js")]
    [InlineData("/.%5Cdist/app.js")]
    [InlineData("/x%5C..%5Cdist/app.js")]
    [InlineData("/assets/..%5Cdist/app.js")]
    [InlineData("/dist./app.js")]
    [InlineData("/dist%20/app.js")]
    [InlineData("/images/logo.png")]
    [InlineData("/js/app.js")]
    [InlineData("/Localizations/en.VirtoCommerce.Platform.json")]
    [InlineData("/scripts/platformWebApp.pluginLoader.js")]
    [InlineData("/src/js/vendor.js")]
    [InlineData("/vendor/x.js")]
    [InlineData("/$(Platform)/Scripts/app/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/DIST/style.css")]
    [InlineData("/modules/$(VirtoCommerce.Import)//dist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist./app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist%20/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/x%5C..%5Cdist/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Scripts/blades/import.tpl.html")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content/import-app/index.html")]
    [InlineData("/modules/$(VirtoCommerce.Import)/Content%5Cimport-app/index.html")]
    [InlineData("/modules//$(VirtoCommerce.Import)/dist/app.js")]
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
    [InlineData("/api/users/domain%5Cname", "/api/users/domain%5Cname")]
    [InlineData("/health", "/health")]
    [InlineData("/swagger/index.html", "/swagger/index.html")]
    [InlineData("/favicon.ico", "/favicon.ico")]
    [InlineData("/robots.txt", "/robots.txt")]
    [InlineData("/assets/catalog/image.png", "/assets/catalog/image.png")]
    [InlineData("/cms-content/Themes/style.css", "/cms-content/Themes/style.css")]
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
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/admin-shell/remoteEntry.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/plugins/platform/remoteEntry.js")]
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
            ChangeModule(modules, "VirtoCommerce.Import", isInstalled, error));

        (await GetStatusCodeAsync(host, "/modules/$(VirtoCommerce.Import)/Content/import-app/index.html")).Should().Be(HttpStatusCode.NotFound);
        (await GetAsync(host, "/apps/import-app/")).Should().Be("/");
    }

    [Theory]
    [InlineData("", "Content/my-app")]
    [InlineData("<contentPath></contentPath>", "Content/my-app")]
    [InlineData("<contentPath>Content/wwwroot</contentPath>", "Content/wwwroot")]
    [InlineData("<contentPath>.\\Content\\wwwroot\\</contentPath>", "Content/wwwroot")]
    public async Task Get_UIDisabled_OnlyTheFolderAnAppIsServedFromIsClosed(string contentPathElement, string closedFolder)
    {
        var manifest = $"""
            <module><id>X</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
              <apps><app id="my-app">{contentPathElement}</app></apps>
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
    [InlineData("/apps/import-app/", "/apps/import-app/")]
    [InlineData("/apps/import-app/app.js", "/apps/import-app/app.js")]
    [InlineData("/modules/$(VirtoCommerce.Import)/dist/app.js", "/modules/$(VirtoCommerce.Import)/dist/app.js")]
    [InlineData("/dist/app.js", "/dist/app.js")]
    public async Task Get_UIEnabled_UIFileIsServed(string url, string expectedPath)
    {
        using var host = await CreateHostAsync(enable: true);

        (await GetAsync(host, url)).Should().Be(expectedPath);
    }

    [Fact]
    public async Task Get_OptionsCannotBeRead_OtherRequestsAreServed()
    {
        using var host = await CreateHostAsync(() => throw new InvalidOperationException("Failed to convert configuration value '' at 'VirtoCommerce:PlatformUI:Enable' to type 'System.Boolean'."));

        (await GetAsync(host, "/api/ping")).Should().Be("/api/ping");
        (await GetAsync(host, "/health")).Should().Be("/health");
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

    [Fact]
    public async Task Get_UIDisabled_RootOfAnAppKeepsItsOriginalPathForTheOuterMiddleware()
    {
        const string url = "/apps/import-app/";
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
        var modules = (manifests ?? [ImportModule, XFrontendModule])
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

                    app.UseMiddleware<PlatformUIDisabledMiddleware>();

                    app.Run(context => context.Response.WriteAsync(context.Request.Path));
                }))
            .StartAsync();
    }
}
