using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// The platform's security headers policy writes Content-Security-Policy when the response starts. A response that
/// already asks for the sandbox directive (a module endpoint returning an uploaded file) must keep it.
/// </summary>
public class SecurityHeadersSandboxTests
{
    [Theory]
    [InlineData("/own-sandbox")]
    [InlineData("/sandbox-document")]
    public async Task Response_AskingForSandbox_KeepsItInPlatformPolicy(string path)
    {
        using var host = await CreateHostAsync();

        var response = await host.GetTestClient().GetAsync(path, TestContext.Current.CancellationToken);

        var csp = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
        csp.Should().Contain("sandbox");
        csp.Should().Contain("object-src 'none'");
    }

    [Fact]
    public async Task OtherResponse_HasNoSandbox()
    {
        using var host = await CreateHostAsync();

        var response = await host.GetTestClient().GetAsync("/plain", TestContext.Current.CancellationToken);

        var csp = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
        csp.Should().NotContain("sandbox");
        csp.Should().Contain("object-src 'none'");
    }

    [Theory]
    [InlineData("sandbox", true)]
    [InlineData("SANDBOX", true)]
    [InlineData("object-src 'none'; sandbox allow-downloads", true)]
    [InlineData("default-src 'self'", false)]
    [InlineData("script-src 'self' https://sandbox.example.com", false)]
    [InlineData(null, false)]
    public void IsSandboxRequested_ReadsTheResponsePolicy(string policy, bool expected)
    {
        var context = new DefaultHttpContext();
        if (policy != null)
        {
            context.Response.Headers.ContentSecurityPolicy = policy;
        }

        context.IsSandboxRequested().Should().Be(expected);
    }

    private static Task<IHost> CreateHostAsync()
    {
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
                    app.Run(context =>
                    {
                        if (context.Request.Path == "/own-sandbox")
                        {
                            // what a module controller does for an uploaded file
                            context.Response.Headers.ContentSecurityPolicy = "sandbox";
                        }
                        else if (context.Request.Path == "/sandbox-document")
                        {
                            context.SandboxDocument();
                        }

                        return context.Response.WriteAsync("ok");
                    });
                }))
            .StartAsync();
    }
}
