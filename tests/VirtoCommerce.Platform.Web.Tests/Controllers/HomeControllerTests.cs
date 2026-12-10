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
        var controller = CreateController(new PlatformUIOptions { Enable = false }, new SwaggerPlatformOptions());

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.ContentType.Should().Be("text/html; charset=utf-8");
        content.Content.Should().Contain("The admin UI is turned off on this instance.");
    }

    [Fact]
    public async Task Index_PlatformUIDisabledSwaggerDisabled_OmitsApiDocumentationLink()
    {
        var controller = CreateController(new PlatformUIOptions { Enable = false }, new SwaggerPlatformOptions { Enable = false });

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().NotContain("/docs");
        content.Content.Should().Contain("/health");
    }

    [Fact]
    public async Task Index_PlatformUIDisabledSwaggerEnabled_ShowsApiDocumentationLink()
    {
        var controller = CreateController(new PlatformUIOptions { Enable = false }, new SwaggerPlatformOptions { Enable = true });

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Contain("""<a href="/docs">API documentation</a>""");
    }

    [Fact]
    public async Task Index_PlatformUIDisabledPathBaseNeedsEncoding_HtmlEncodesLinks()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.PathBase = "/a\"b";
        var controller = CreateController(new PlatformUIOptions { Enable = false }, new SwaggerPlatformOptions { Enable = true }, httpContext);

        var result = await controller.Index();

        var content = result.Should().BeOfType<ContentResult>().Subject;
        content.Content.Should().Contain("&quot;");
        content.Content.Should().NotContain("/a\"b/");
    }

    private static HomeController CreateController(PlatformUIOptions platformUIOptions, SwaggerPlatformOptions swaggerPlatformOptions, HttpContext httpContext = null)
    {
        var licenseProvider = new LicenseProvider(Options.Create(new PlatformOptions()), () => null);

        return new HomeController(
            Options.Create(new PlatformOptions()),
            Options.Create(new WebAnalyticsOptions()),
            Options.Create(new LocalStorageModuleCatalogOptions()),
            Options.Create(new PushNotificationOptions()),
            Options.Create(platformUIOptions),
            Options.Create(swaggerPlatformOptions),
            licenseProvider,
            new Mock<ISettingsManager>().Object)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext ?? new DefaultHttpContext() },
        };
    }
}
