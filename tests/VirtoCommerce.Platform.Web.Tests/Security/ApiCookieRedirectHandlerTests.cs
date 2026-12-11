using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VirtoCommerce.Platform.Web.Security.Authentication;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class ApiCookieRedirectHandlerTests
{
    private const string LoginUri = "https://localhost:5001/?ReturnUrl=%2Fapi%2Fplatform%2Fsettings";
    private const string AccessDeniedUri = "https://localhost:5001/my-access-denied?ReturnUrl=%2F";

    [Theory]
    // The regression: API calls from the admin SPA must not be redirected to the login page.
    [InlineData("/api/platform/settings/VirtoCommerce.Platform.Security.AccountTypes")]
    [InlineData("/api/platform/security/users/search")]
    // Path matching is case-insensitive.
    [InlineData("/API/platform/settings")]
    // The prefix itself is an API request.
    [InlineData("/api")]
    public async Task HandleAsync_ApiPath_SetsStatusCodeAndDoesNotRedirect(string path)
    {
        var context = CreateContext(path);

        await ApiCookieRedirectHandler.HandleAsync(context, StatusCodes.Status401Unauthorized);

        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.Response.Headers.Location.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_ApiPath_AccessDenied_SetsForbidden()
    {
        var context = CreateContext("/api/platform/security/users/search");

        await ApiCookieRedirectHandler.HandleAsync(context, StatusCodes.Status403Forbidden);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        context.Response.Headers.Location.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_AjaxRequestOutsideApiPath_SetsStatusCode()
    {
        // SignalR marks hub negotiation as an AJAX request. It relied on the framework's built-in
        // AJAX special case, which this handler replaces - the 401 must be preserved.
        var context = CreateContext("/pushNotificationHub/negotiate", isAjax: true);

        await ApiCookieRedirectHandler.HandleAsync(context, StatusCodes.Status401Unauthorized);

        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Theory]
    // Browser navigation must keep redirecting, the OpenID Connect authorization flow depends on it.
    [InlineData("/connect/authorize")]
    [InlineData("/")]
    // "apiary" is not the "/api" segment.
    [InlineData("/apiary/docs")]
    public async Task HandleAsync_NonApiPath_RedirectsToLoginPage(string path)
    {
        var context = CreateContext(path);

        await ApiCookieRedirectHandler.HandleAsync(context, StatusCodes.Status401Unauthorized);

        context.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        context.Response.Headers.Location.ToString().Should().Be(LoginUri);
    }

    [Fact]
    public async Task ForbidAsync_ApiPath_SetsForbiddenAndDoesNotRedirect()
    {
        var context = CreateContext("/api/platform/security/users/search");

        await ApiCookieRedirectHandler.ForbidAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        context.Response.Headers.Location.Should().BeEmpty();
    }

    [Fact]
    public async Task ForbidAsync_NonApiPath_SetsForbiddenAndDoesNotRedirect()
    {
        var context = CreateContext("/");

        await ApiCookieRedirectHandler.ForbidAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        context.Response.Headers.Location.Should().BeEmpty();
    }

    [Theory]
    [InlineData("/", false, StatusCodes.Status302Found, AccessDeniedUri)]
    [InlineData("/connect/authorize", false, StatusCodes.Status302Found, AccessDeniedUri)]
    [InlineData("/api/platform/security/users/search", false, StatusCodes.Status403Forbidden, "")]
    [InlineData("/pushNotificationHub/negotiate", true, StatusCodes.Status403Forbidden, "")]
    public async Task ForbidAsync_AccessDeniedPathIsSet_RedirectsAllButApiRequests(string path, bool isAjax, int expectedStatusCode, string expectedLocation)
    {
        var context = CreateContext(path, isAjax, accessDeniedPath: "/my-access-denied", redirectUri: AccessDeniedUri);

        await ApiCookieRedirectHandler.ForbidAsync(context);

        context.Response.StatusCode.Should().Be(expectedStatusCode);
        context.Response.Headers.Location.ToString().Should().Be(expectedLocation);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Forbidden, null)]
    [InlineData("/my-access-denied", HttpStatusCode.Redirect, "/my-access-denied")]
    public async Task ForbidAsync_CalledByTheCookieHandler_RedirectsOnlyToAPathThatWasSet(string accessDeniedPath, HttpStatusCode expectedStatusCode, string expectedLocationPath)
    {
        // The cookie handler fills in the default path when nobody has set one
        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder => webBuilder
                .UseTestServer()
                .ConfigureServices(services => services
                    .AddAuthentication()
                    .AddCookie(options =>
                    {
                        options.AccessDeniedPath = accessDeniedPath;
                        options.Events.OnRedirectToAccessDenied = ApiCookieRedirectHandler.ForbidAsync;
                    }))
                .Configure(app => app.Run(context => context.ForbidAsync(CookieAuthenticationDefaults.AuthenticationScheme))))
            .StartAsync(TestContext.Current.CancellationToken);
        using var client = host.GetTestClient();

        using var response = await client.GetAsync("/page", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expectedStatusCode);
        (response.Headers.Location?.AbsolutePath).Should().Be(expectedLocationPath);
    }

    private static RedirectContext<CookieAuthenticationOptions> CreateContext(string path, bool isAjax = false, string accessDeniedPath = null, string redirectUri = LoginUri)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = path;

        if (isAjax)
        {
            httpContext.Request.Headers.XRequestedWith = "XMLHttpRequest";
        }

        var scheme = new AuthenticationScheme(IdentityConstants.ApplicationScheme, displayName: null, typeof(CookieAuthenticationHandler));

        var options = new CookieAuthenticationOptions { AccessDeniedPath = accessDeniedPath };

        return new RedirectContext<CookieAuthenticationOptions>(httpContext, scheme, options, new AuthenticationProperties(), redirectUri);
    }
}
