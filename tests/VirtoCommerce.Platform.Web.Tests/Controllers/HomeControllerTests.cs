using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.PushNotifications;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Web.Controllers;
using VirtoCommerce.Platform.Web.Infrastructure;
using VirtoCommerce.Platform.Web.Licensing;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers;

public class HomeControllerTests
{
    [Fact]
    public async Task Index_PlatformUIDisabled_ReturnsNotFound()
    {
        var controller = CreateController(new PlatformUIOptions { Enable = false });

        var result = await controller.Index();

        result.Should().BeOfType<NotFoundResult>();
    }

    private static HomeController CreateController(PlatformUIOptions platformUIOptions)
    {
        var licenseProvider = new LicenseProvider(Options.Create(new PlatformOptions()), () => null);

        return new HomeController(
            Options.Create(new PlatformOptions()),
            Options.Create(new WebAnalyticsOptions()),
            Options.Create(new LocalStorageModuleCatalogOptions()),
            Options.Create(new PushNotificationOptions()),
            Options.Create(platformUIOptions),
            licenseProvider,
            new Mock<ISettingsManager>().Object);
    }
}
