using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Web.Extensions;
using VirtoCommerce.Platform.Web.Infrastructure.AdminUI;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Infrastructure;

/// <summary>
/// An <see cref="AdminUIHosting.App"/> admin UI at the site root, through the static-file middlewares the platform
/// registers for a module and its apps (UseModulesAndAppsFiles itself) rather than stand-in endpoints.
/// </summary>
public sealed class AdminUIStaticAppTests : IDisposable
{
    private const string AdminShellModule = """
        <module><id>VirtoCommerce.AdminShell</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="admin-shell"><title>Admin Shell</title><adminUI priority="50" /></app></apps>
        </module>
        """;

    // An Endpoint-hosted AngularJS admin: its mount rewrites /apps/platform/... to the site's own routes
    private const string AngularJsModule = """
        <module><id>VirtoCommerce.AdminAngularJs</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="platform"><title>Commerce Manager</title><adminUI priority="100" hosting="Endpoint" /></app></apps>
        </module>
        """;

    private const string IndexHtml = "<html><script type=\"module\" src=\"/apps/admin-shell/index123.js\"></script></html>";

    private readonly string _moduleFolder;
    private readonly string _angularJsModuleFolder;

    public AdminUIStaticAppTests()
    {
        _moduleFolder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "admin-shell-module-" + Guid.NewGuid().ToString("N"))).FullName;
        var appFolder = Directory.CreateDirectory(Path.Combine(_moduleFolder, "Content", "admin-shell")).FullName;
        File.WriteAllText(Path.Combine(appFolder, "index.html"), IndexHtml);
        File.WriteAllText(Path.Combine(appFolder, "index123.js"), "console.log('shell')");

        _angularJsModuleFolder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "angularjs-module-" + Guid.NewGuid().ToString("N"))).FullName;
        var angularJsAppFolder = Directory.CreateDirectory(Path.Combine(_angularJsModuleFolder, "Content", "platform")).FullName;
        File.WriteAllText(Path.Combine(angularJsAppFolder, "x.js"), "console.log('angularjs')");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?returnUrl=%2F")]
    [InlineData("/apps/admin-shell/")]
    public async Task Get_AppAdminUIAtTheRoot_ServesItsIndexPage(string url)
    {
        using var host = await CreateHostAsync();
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Be(IndexHtml);
    }

    [Fact]
    public async Task Head_AppAdminUIAtTheRoot_IsAnswered()
    {
        using var host = await CreateHostAsync();
        using var client = host.GetTestClient();

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_AppFilesByTheirAbsoluteUrls_AreServed()
    {
        using var host = await CreateHostAsync();
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/apps/admin-shell/index123.js", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Get_RootWithAdminUIOff_ServesThePlatformPageNotTheApp()
    {
        using var host = await CreateHostAsync(enable: false);

        var html = await host.GetTestClient().GetStringAsync("/", TestContext.Current.CancellationToken);

        html.Should().Contain("The admin UI is turned off");
    }

    [Fact]
    public async Task Get_AppFileWithAdminUIOff_IsNotServed()
    {
        using var host = await CreateHostAsync(enable: false);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/apps/admin-shell/index123.js", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.NotFound)]
    public async Task Get_AppFileThroughTheModuleFolder_IsServedOnlyWhileTheAdminUIIsOn(bool enable, HttpStatusCode expected)
    {
        using var host = await CreateHostAsync(enable);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/modules/$(VirtoCommerce.AdminShell)/Content/admin-shell/index123.js", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expected);
    }

    [Theory]
    [InlineData("/apps/platform/apps/admin-shell/index123.js")]
    [InlineData("/apps/platform/apps/platform/x.js")]
    public async Task Get_AppFileThroughAnEndpointAdminUIMount_IsNotServedWhileTheAdminUIIsOff(string url)
    {
        using var host = await CreateHostAsync(enable: false, withAngularJs: true);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_AppFileThroughAnEndpointAdminUIMount_IsServedWhileTheAdminUIIsOn()
    {
        using var host = await CreateHostAsync(enable: true, withAngularJs: true);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/apps/platform/apps/admin-shell/index123.js", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/modules/$(VirtoCommerce.AdminShell)/Content//admin-shell/index123.js")]
    [InlineData("/modules/$(VirtoCommerce.AdminShell)//Content/admin-shell/index123.js")]
    public async Task Get_AppFileThroughTheModuleFolderWithRepeatedSlashes_IsNotServedWhileTheAdminUIIsOff(string url)
    {
        using var host = await CreateHostAsync(enable: false);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    public void Dispose()
    {
        Directory.Delete(_moduleFolder, recursive: true);
        Directory.Delete(_angularJsModuleFolder, recursive: true);
    }

    private Task<IHost> CreateHostAsync(bool enable = true, bool withAngularJs = false)
    {
        var module = new ManifestModuleInfo().LoadFromManifest(ManifestReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(AdminShellModule))));
        module.FullPhysicalPath = _moduleFolder;
        var modules = new List<ManifestModuleInfo> { module };
        if (withAngularJs)
        {
            var angularJsModule = new ManifestModuleInfo().LoadFromManifest(ManifestReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(AngularJsModule))));
            angularJsModule.FullPhysicalPath = _angularJsModuleFolder;
            modules.Add(angularJsModule);
        }

        var moduleService = new Mock<IModuleService>();
        moduleService.Setup(x => x.GetInstalledModules()).Returns(modules);
        var options = new Mock<IOptionsMonitor<PlatformUIOptions>>();
        options.Setup(x => x.CurrentValue).Returns(new PlatformUIOptions { Enable = enable });
        var service = new AdminUIAppService(moduleService.Object, options.Object, NullLogger<AdminUIAppService>.Instance);

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddSingleton<IAdminUIAppService>(service);
                    services.AddSingleton<MatcherPolicy, AdminUIMatcherPolicy>();
                    services.Configure<PlatformUIOptions>(x => x.Enable = enable);
                    services.AddRouting();
                })
                .Configure(app =>
                {
                    // The order of Startup.ConfigureRequestPipeline: admin UI routing, routing, then the apps' static files
                    app.UseMiddleware<AdminUIMiddleware>();
                    app.UseRouting();
                    app.UseModulesAndAppsFiles(modules);

                    app.UseEndpoints(endpoints => endpoints.MapPlatformLandingPage());
                }))
            .StartAsync();
    }
}
