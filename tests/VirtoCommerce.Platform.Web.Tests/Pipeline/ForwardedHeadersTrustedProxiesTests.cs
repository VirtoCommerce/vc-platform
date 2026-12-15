using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Pipeline;

/// <summary>
/// Forwarded headers are taken only from the configured proxies when they are listed; with none listed, from any address (unchanged).
/// </summary>
[Collection(PlatformPipelineCollection.Name)]
public class ForwardedHeadersTrustedProxiesTests
{
    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "10.0.0.1")]
    [InlineData("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/24")]
    public async Task ForwardedHost_FromATrustedProxy_IsApplied(string key, string value)
    {
        var host = await SendFromAsync(new() { [key] = value }, "10.0.0.1");

        host.Should().Be("platform.example.com");
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "10.0.0.1")]
    [InlineData("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/24")]
    public async Task ForwardedHost_FromAnotherAddress_IsIgnored(string key, string value)
    {
        var host = await SendFromAsync(new() { [key] = value }, "192.0.2.10");

        host.Should().Be("localhost");
    }

    [Fact]
    public async Task ForwardedHost_WithoutTrustedProxies_IsAppliedFromAnyAddress()
    {
        // Unchanged behavior when no proxy is configured
        var host = await SendFromAsync([], "192.0.2.10");

        host.Should().Be("platform.example.com");
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "not-an-address")]
    [InlineData("ForwardedHeaders:KnownIPNetworks:0", "10.0.0.0/99")]
    public void InvalidTrustedProxy_FailsAtStartup(string key, string value)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string> { [key] = value }).Build();
        var services = new ServiceCollection();
        services.AddForwardedHeaders(configuration);

        var act = () => services.BuildServiceProvider().GetRequiredService<Microsoft.Extensions.Options.IOptions<ForwardedHeadersOptions>>().Value;

        act.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    private static async Task<string> SendFromAsync(Dictionary<string, string> settings, string remoteAddress)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services => services.AddForwardedHeaders(configuration))
                .Configure(app =>
                {
                    app.UseForwardedHeaders();
                    app.Run(context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status200OK;
                        return Task.CompletedTask;
                    });
                }))
            .StartAsync(TestContext.Current.CancellationToken);

        var context = await host.GetTestServer().SendAsync(request =>
        {
            request.Request.Method = HttpMethods.Get;
            request.Request.Path = "/";
            request.Request.Host = new HostString("localhost");
            request.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
            request.Request.Headers["X-Forwarded-For"] = "203.0.113.7";
            request.Request.Headers["X-Forwarded-Host"] = "platform.example.com";
        }, TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken);

        return context.Request.Host.Value;
    }
}
