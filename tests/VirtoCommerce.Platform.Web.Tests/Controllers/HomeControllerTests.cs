using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.PushNotifications;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Swagger;
using VirtoCommerce.Platform.Web.Controllers;
using VirtoCommerce.Platform.Web.Infrastructure;
using VirtoCommerce.Platform.Web.Licensing;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers;

public class HomeControllerTests
{
    [Fact]
    public async Task Index_PlatformUIDisabled_ReturnsAdminUITurnedOffPage()
    {
        var controller = CreateController(swaggerEnable: false);

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.ContentType.Should().Be("text/html; charset=utf-8");
        content.Content.Should().Contain("The admin UI is turned off on this instance.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Index_PlatformUIDisabled_ShowsApiDocumentationLinkOnlyWhenSwaggerEnabled(bool swaggerEnable)
    {
        var controller = CreateController(swaggerEnable);

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Contains("/docs").Should().Be(swaggerEnable);
        content.Content.Should().Contain("/health");
    }

    [Fact]
    public async Task Index_PlatformUIDisabledPathBaseNeedsEncoding_HtmlEncodesLinks()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.PathBase = "/a&b";
        var controller = CreateController(swaggerEnable: true, httpContext);

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Contain("/a&amp;b/health");
        content.Content.Should().NotContain("/a&b/");
    }

    [Fact]
    public async Task Index_PathBaseWithAReservedCharacter_LinksKeepItEscaped()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.PathBase = "/a#b";
        var controller = CreateController(swaggerEnable: true, httpContext);

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Contain("href=\"/a%23b/health\"");
    }

    private static HomeController CreateController(bool swaggerEnable, HttpContext httpContext = null)
    {
        var licenseProvider = new LicenseProvider(Options.Create(new PlatformOptions()), () => null);
        var platformUIOptions = new Mock<IOptionsMonitor<PlatformUIOptions>>();
        platformUIOptions.Setup(x => x.CurrentValue).Returns(new PlatformUIOptions { Enable = false });

        return new HomeController(
            Options.Create(new PlatformOptions()),
            Options.Create(new WebAnalyticsOptions()),
            Options.Create(new LocalStorageModuleCatalogOptions()),
            Options.Create(new PushNotificationOptions()),
            platformUIOptions.Object,
            Options.Create(new SwaggerPlatformOptions { Enable = swaggerEnable }),
            licenseProvider,
            new Mock<ISettingsManager>().Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext ?? new DefaultHttpContext() },
        };
    }
}
