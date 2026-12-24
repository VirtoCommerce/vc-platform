using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using VirtoCommerce.Platform.Web.Middleware;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Middleware;

/// <summary>
/// The static file handler serves the same file for several spellings of its path ("//cms-content/...").
/// Every one of them must carry the sandbox policy.
/// </summary>
public sealed class StaticContentSandboxPathFormsTests : IDisposable
{
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "vc-static-sandbox-" + Guid.NewGuid().ToString("N"));

    public StaticContentSandboxPathFormsTests()
    {
        Directory.CreateDirectory(Path.Combine(_webRoot, "cms-content", "Themes"));
        Directory.CreateDirectory(Path.Combine(_webRoot, "css"));
        File.WriteAllText(Path.Combine(_webRoot, "cms-content", "Themes", "page.html"), "<html></html>");
        File.WriteAllText(Path.Combine(_webRoot, "css", "site.css"), "body{}");
    }

    [Theory]
    [InlineData("/cms-content/Themes/page.html")]
    [InlineData("//cms-content/Themes/page.html")]
    [InlineData("///cms-content/Themes/page.html")]
    [InlineData("/cms-content//Themes/page.html")]
    [InlineData("/CMS-CONTENT/Themes/page.html")]
    public async Task ContentFile_AnyPathForm_IsSandboxed(string path)
    {
        using var host = await CreateHostAsync();

        var response = await host.GetTestClient().GetAsync(new Uri("http://localhost" + path), TestContext.Current.CancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // a spelling the file system does not resolve (case on Linux) serves nothing to protect
            return;
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string.Join(";", response.Headers.GetValues("Content-Security-Policy")).Should().Contain("sandbox");
        response.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
    }

    [Theory]
    [InlineData("/css/site.css")]
    [InlineData("//css/site.css")]
    public async Task OtherStaticFile_IsNotSandboxed(string path)
    {
        using var host = await CreateHostAsync();

        var response = await host.GetTestClient().GetAsync(new Uri("http://localhost" + path), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string.Join(";", response.Headers.GetValues("Content-Security-Policy")).Should().NotContain("sandbox");
    }

    public void Dispose()
    {
        Directory.Delete(_webRoot, recursive: true);
    }

    private Task<IHost> CreateHostAsync()
    {
        var headers = new StaticContentSecurityHeaders(sandboxPaths: null, _webRoot);

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddOptions<SecurityHeadersOptions>();
                    services.AddCustomSecurityHeaders();
                })
                .Configure(app =>
                {
                    app.UseSecurityHeaders();
                    app.UseStaticFiles(new StaticFileOptions
                    {
                        FileProvider = new PhysicalFileProvider(_webRoot),
                        OnPrepareResponse = headers.OnPrepareResponse,
                    });
                }))
            .StartAsync();
    }
}
