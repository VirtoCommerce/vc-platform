using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Modules;
using VirtoCommerce.Platform.Web.Security;
using VirtoCommerce.Platform.Web.Tests.Pipeline;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// The Cross-Origin-Resource-Policy header of what the platform's own pipeline answers: the security headers
/// middleware in front of <see cref="Startup.ConfigureRequestPipeline"/>, with a file in the web root, in a module
/// folder and in a module app. SecurityHeaders:StaticFilesResourcePolicy changes the header of the files of the web
/// root and of module folders, and of nothing else.
/// </summary>
[Collection(PlatformPipelineCollection.Name)]
public sealed class StaticFilesResourcePolicyTests : IDisposable
{
    private const string ResourcePolicyHeader = "Cross-Origin-Resource-Policy";

    private const string ModuleManifest = """
        <module><id>Test.StaticFiles</id><version>3.1000.0</version><platformVersion>3.1000.0</platformVersion>
          <apps><app id="test-app"><title>Test App</title></app></apps>
        </module>
        """;

    // The file system asset provider keeps product images under the web root
    private const string WebRootFile = "/assets/catalog/image.png";
    private const string ModuleFile = "/modules/$(Test.StaticFiles)/Scripts/module.js";
    private const string AppFile = "/apps/test-app/app.js";
    private const string AppIndexPage = "/apps/test-app/";

    private const string MissingWebRootFile = "/assets/catalog/missing.png";
    private const string MissingModuleFile = "/modules/$(Test.StaticFiles)/Scripts/missing.js";
    private const string ApiPath = "/api/test";
    // Looks like a file of the web root, but an endpoint answers it
    private const string EndpointInWebRootPath = "/assets/catalog/endpoint.png";

    private readonly string _siteFolder;
    private readonly ModuleBootstrapper _previousBootstrapper;

    public StaticFilesResourcePolicyTests()
    {
        _siteFolder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "vc-resource-policy-" + Guid.NewGuid().ToString("N"))).FullName;

        WriteFile("wwwroot/assets/catalog/image.png", "image");
        WriteFile("modules/Test.StaticFiles/module.manifest", ModuleManifest);
        WriteFile("modules/Test.StaticFiles/Scripts/module.js", "console.log('module')");
        WriteFile("modules/Test.StaticFiles/Content/test-app/index.html", "<html></html>");
        WriteFile("modules/Test.StaticFiles/Content/test-app/app.js", "console.log('app')");

        // UseModulesAndAppsFiles takes the modules from the process-wide bootstrapper
        var bootstrapper = new ModuleBootstrapper(NullLoggerFactory.Instance, new LocalStorageModuleCatalogOptions { DiscoveryPath = Path.Combine(_siteFolder, "modules") }).Discover();
        _previousBootstrapper = ModuleBootstrapper.Instance;
        ModuleBootstrapper.Instance = bootstrapper;
    }

    // "Default is today's behavior": with nothing configured the files carry what every other response carries.
    // The status proves each file row was really served, so same-site is not just the answer to a 404.
    [Theory]
    [InlineData(WebRootFile, HttpStatusCode.OK)]
    [InlineData(ModuleFile, HttpStatusCode.OK)]
    [InlineData(AppFile, HttpStatusCode.OK)]
    [InlineData(AppIndexPage, HttpStatusCode.OK)]
    [InlineData(ApiPath, HttpStatusCode.OK)]
    [InlineData(MissingWebRootFile, HttpStatusCode.NotFound)]
    public async Task Get_WithoutTheSetting_EveryResponseIsSameSite(string path, HttpStatusCode expectedStatus)
    {
        using var host = await StartHostAsync(resourcePolicy: null);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expectedStatus);
        GetResourcePolicy(response).Should().Be("same-site");
    }

    // The files the setting covers: the web root's and a module folder's
    [Theory]
    [InlineData(WebRootFile)]
    [InlineData(ModuleFile)]
    public async Task Get_WithCrossOrigin_AStaticFileIsCrossOrigin(string path)
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        GetResourcePolicy(response).Should().Be("cross-origin");
    }

    // A module app is an application of its own, not a file for the pages of other sites: its files and its index
    // page are served as static files too, and keep same-site.
    [Theory]
    [InlineData(AppFile)]
    [InlineData(AppIndexPage)]
    public async Task Get_WithCrossOrigin_AModuleAppFileStaysSameSite(string path)
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        GetResourcePolicy(response).Should().Be("same-site");
    }

    // The weak policy must never reach anything but a served file. A served file decides, not the request path:
    // a path under a static files folder with no file behind it ends as a 404 or as an endpoint's answer.
    [Theory]
    [InlineData(ApiPath, HttpStatusCode.OK)]
    [InlineData(EndpointInWebRootPath, HttpStatusCode.OK)]
    [InlineData(MissingWebRootFile, HttpStatusCode.NotFound)]
    [InlineData(MissingModuleFile, HttpStatusCode.NotFound)]
    public async Task Get_WithCrossOrigin_AResponseThatIsNotAServedFileStaysSameSite(string path, HttpStatusCode expectedStatus)
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expectedStatus);
        GetResourcePolicy(response).Should().Be("same-site");
    }

    // HEAD is answered without a body, so the headers go out when the request ends, not on a first write.
    [Fact]
    public async Task Head_WithCrossOrigin_AStaticFileIsCrossOrigin()
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, WebRootFile), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        GetResourcePolicy(response).Should().Be("cross-origin");
    }

    // A browser merges the headers of a 304 into the copy it has cached: a same-site here would block
    // the image again on the first revalidation.
    [Fact]
    public async Task Get_WithCrossOrigin_ANotModifiedStaticFileIsCrossOrigin()
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();
        using var first = await client.GetAsync(WebRootFile, TestContext.Current.CancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, WebRootFile);
        request.Headers.IfNoneMatch.Add(first.Headers.ETag);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotModified);
        GetResourcePolicy(response).Should().Be("cross-origin");
    }

    // Media elements and PDF viewers ask for byte ranges; the 206 takes another path through the middleware.
    [Fact]
    public async Task Get_WithCrossOrigin_ARangeOfAStaticFileIsCrossOrigin()
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, WebRootFile);
        request.Headers.Range = new RangeHeaderValue(0, 1);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        GetResourcePolicy(response).Should().Be("cross-origin");
    }

    // An error is not a file, even when the static file middleware found the file first. A range the file does not
    // have is the error that is easy to get; the same rule keeps same-site on the 404 or the error page that follows
    // a file deleted or locked between the lookup and the read.
    [Fact]
    public async Task Get_WithCrossOrigin_ARefusedRangeOfAStaticFileStaysSameSite()
    {
        using var host = await StartHostAsync("CrossOrigin");
        using var client = host.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, WebRootFile);
        request.Headers.Range = new RangeHeaderValue(1000, 1001);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.RequestedRangeNotSatisfiable);
        GetResourcePolicy(response).Should().Be("same-site");
    }

    // The three values of the header, spelled like the other SecurityHeaders settings or as the header spells them,
    // and compared ignoring case. An empty value is "not set".
    [Theory]
    [InlineData("SameSite", "same-site")]
    [InlineData("SameOrigin", "same-origin")]
    [InlineData("CrossOrigin", "cross-origin")]
    [InlineData("crossorigin", "cross-origin")]
    [InlineData("same-site", "same-site")]
    [InlineData("same-origin", "same-origin")]
    [InlineData("cross-origin", "cross-origin")]
    [InlineData("Cross-Origin", "cross-origin")]
    [InlineData("", "same-site")]
    public async Task Get_WithEachValueOfTheSetting_AStaticFileGetsThatPolicy(string resourcePolicy, string expectedHeader)
    {
        using var host = await StartHostAsync(resourcePolicy);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(WebRootFile, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        GetResourcePolicy(response).Should().Be(expectedHeader);
    }

    // An unknown value is not checked, like the other SecurityHeaders settings: the platform starts, and the files
    // keep same-site.
    [Fact]
    public async Task Get_WithAnUnknownValue_AStaticFileIsSameSite()
    {
        using var host = await StartHostAsync("Anywhere");
        using var client = host.GetTestClient();

        using var response = await client.GetAsync(WebRootFile, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        GetResourcePolicy(response).Should().Be("same-site");
    }

    public void Dispose()
    {
        ModuleBootstrapper.Instance = _previousBootstrapper;

        try
        {
            Directory.Delete(_siteFolder, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp directory is not worth failing a test over.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }
    }

    private Task<IHost> StartHostAsync(string resourcePolicy)
    {
        return CreateHostBuilder(resourcePolicy).StartAsync(TestContext.Current.CancellationToken);
    }

    private IHostBuilder CreateHostBuilder(string resourcePolicy)
    {
        var settings = new Dictionary<string, string>();
        if (resourcePolicy != null)
        {
            settings["SecurityHeaders:StaticFilesResourcePolicy"] = resourcePolicy;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .UseContentRoot(_siteFolder)
                .UseWebRoot(Path.Combine(_siteFolder, "wwwroot"))
                .ConfigureServices(services =>
                {
                    services.Configure<PlatformOptions>(_ => { });
                    services.AddRouting();
                    services.AddAuthentication();
                    services.AddAuthorization();

                    // The two calls of Startup.ConfigureServices that set the security headers up
                    // (the method itself needs a database, so it can't run here).
                    services.AddCustomSecurityHeaders();
                    services.AddOptions<SecurityHeadersOptions>().Bind(configuration.GetSection("SecurityHeaders")).ValidateDataAnnotations();
                })
                .Configure(app =>
                {
                    // The order of Startup.Configure: the security headers middleware, then static files and endpoints
                    app.UseSecurityHeaders();

                    Startup.ConfigureRequestPipeline(app, configuration, app.ApplicationServices.GetRequiredService<IWebHostEnvironment>());

                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapGet(ApiPath, context => context.Response.WriteAsync("api"));
                        endpoints.MapGet(EndpointInWebRootPath, context => context.Response.WriteAsync("endpoint"));
                    });
                }));
    }

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_siteFolder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, content);
    }

    private static string GetResourcePolicy(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues(ResourcePolicyHeader, out var values) ? string.Join(", ", values) : null;
    }
}
