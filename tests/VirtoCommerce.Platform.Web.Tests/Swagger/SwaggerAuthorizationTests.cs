using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Moq;
using OpenIddict.Abstractions;
using Swashbuckle.AspNetCore.Swagger;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.DeveloperTools;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Data.DeveloperTools;
using VirtoCommerce.Platform.Modules;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.Platform.Web.Security.Authorization;
using VirtoCommerce.Platform.Web.Swagger;
using VirtoCommerce.Platform.Web.Tests.Pipeline;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Cache.PlatformWebMockHelper;

namespace VirtoCommerce.Platform.Web.Tests.Swagger;

/// <summary>
/// Sends requests through the platform's UseSwagger with VirtoCommerce:Swagger:RequireAuthorization on.
/// </summary>
[Collection(PlatformPipelineCollection.Name)]
public class SwaggerAuthorizationTests : IAsyncLifetime
{
    private const string DocumentTitle = "swagger-authorization-test-document";
    private const string DocumentPath = "/docs/PlatformUI/swagger.json";
    private const string UserHeader = "X-Test-User";
    private const string PermissionHeader = "X-Test-Permission";
    private const string CustomerHeader = "X-Test-Customer";

    private ModuleBootstrapper _previousBootstrapper;
    private IHost _host;

    public async ValueTask InitializeAsync()
    {
        _previousBootstrapper = ModuleBootstrapper.Instance;
        ModuleBootstrapper.Instance = new ModuleBootstrapper(NullLoggerFactory.Instance, new LocalStorageModuleCatalogOptions());

        try
        {
            _host = await CreateHostAsync();
        }
        catch
        {
            ModuleBootstrapper.Instance = _previousBootstrapper;

            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_host != null)
            {
                await _host.StopAsync();
                _host.Dispose();
            }
        }
        finally
        {
            ModuleBootstrapper.Instance = _previousBootstrapper;
        }
    }

    [Theory]
    [InlineData("/docs/index.html")]
    [InlineData("/DOCS/index.html")]
    [InlineData("/docs/index.js")]
    [InlineData("/docsindex.html")]
    [InlineData(DocumentPath)]
    [InlineData("/docs/PlatformUI/swagger.anything")]
    public async Task Docs_Anonymous_IsChallengedWithoutDocumentation(string path)
    {
        using var response = await GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Docs_SignedInUserFailingThePolicy_IsForbiddenWithoutDocumentation(bool hasPermission, bool isCustomer)
    {
        using var response = await GetAsync(DocumentPath, signedIn: true, hasPermission, isCustomer);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task Document_AuthorizedUser_ForbidsCaching()
    {
        using var response = await GetAsync(DocumentPath, signedIn: true, hasPermission: true);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain(DocumentTitle);
        response.Headers.CacheControl.Should().NotBeNull();
        response.Headers.CacheControl.NoStore.Should().BeTrue();
    }

    [Fact]
    public async Task UI_AuthorizedUser_DisablesTheExternalValidator()
    {
        using var response = await GetAsync("/docs/index.html", signedIn: true, hasPermission: true);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Should().Contain("\"validatorUrl\":\"none\"");
    }

    private async Task<HttpResponseMessage> GetAsync(string path, bool signedIn = false, bool hasPermission = false, bool isCustomer = false)
    {
        using var client = _host.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (signedIn)
        {
            request.Headers.Add(UserHeader, "test-user");
        }

        if (hasPermission)
        {
            request.Headers.Add(PermissionHeader, "true");
        }

        if (isCustomer)
        {
            request.Headers.Add(CustomerHeader, "true");
        }

        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<IHost> CreateHostAsync()
    {
        var permissionsRegistrar = new Mock<IPermissionsRegistrar>();
        permissionsRegistrar.Setup(x => x.GetAllPermissions())
            .Returns([new Permission { Name = PlatformConstants.Security.Permissions.DeveloperToolsAccess }]);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string> { ["VirtoCommerce:Swagger:RequireAuthorization"] = "true" })
            .Build();

        return new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddSwagger(configuration, useAllOfToExtendReferenceSchemas: false);

                    services.AddAuthentication(PlatformConstants.Security.AuthenticationSchemes.MixedScheme)
                        .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(PlatformConstants.Security.AuthenticationSchemes.MixedScheme, _ => { });

                    // The default policy of Startup with AllowApiAccessForCustomers off
                    services.AddAuthorization(options =>
                    {
                        options.DefaultPolicy = new AuthorizationPolicyBuilder(PlatformConstants.Security.AuthenticationSchemes.MixedScheme)
                            .RequireAuthenticatedUser()
                            .RequireAssertion(context => !context.User.HasClaim(OpenIddictConstants.Claims.Role, PlatformConstants.Security.SystemRoles.Customer))
                            .Build();
                    });
                    services.AddSingleton<IAuthorizationPolicyProvider, PermissionAuthorizationPolicyProvider>();
                    services.AddSingleton<IAuthorizationHandler, DefaultPermissionAuthorizationHandler>();
                    services.AddSingleton(permissionsRegistrar.Object);
                    services.AddSingleton<IPlatformMemoryCache>(MemoryCacheMockHelper.GetPlatformMemoryCache());

                    services.AddSingleton<IDeveloperToolRegistrar, DeveloperToolRegistrar>();
                    services.AddSingleton<ISwaggerProvider, StubSwaggerProvider>();
                    services.AddSingleton<IAsyncSwaggerProvider, StubSwaggerProvider>();
                })
                .Configure(app =>
                {
                    app.UseAuthentication();
                    app.UseSwagger();
                }))
            .StartAsync(TestContext.Current.CancellationToken);
    }

    private sealed class StubSwaggerProvider : ISwaggerProvider, IAsyncSwaggerProvider
    {
        public OpenApiDocument GetSwagger(string documentName, string host = null, string basePath = null)
        {
            return new OpenApiDocument { Info = new OpenApiInfo { Title = DocumentTitle, Version = "v1" }, Paths = [] };
        }

        public Task<OpenApiDocument> GetSwaggerAsync(string documentName, string host = null, string basePath = null)
        {
            return Task.FromResult(GetSwagger(documentName, host, basePath));
        }
    }

    private sealed class TestAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var userName))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var claims = new List<Claim> { new(OpenIddictConstants.Claims.Subject, userName.ToString()) };

            if (Request.Headers.ContainsKey(PermissionHeader))
            {
                claims.Add(new Claim(PlatformConstants.Security.Claims.PermissionClaimType, PlatformConstants.Security.Permissions.DeveloperToolsAccess));
            }

            if (Request.Headers.ContainsKey(CustomerHeader))
            {
                claims.Add(new Claim(OpenIddictConstants.Claims.Role, PlatformConstants.Security.SystemRoles.Customer));
            }

            var identity = new ClaimsIdentity(claims, Scheme.Name, OpenIddictConstants.Claims.Name, OpenIddictConstants.Claims.Role);

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
