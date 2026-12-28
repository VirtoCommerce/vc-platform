using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Web.Controllers.Api;
using VirtoCommerce.Platform.Web.Model;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api;

public class SettingsV2ControllerRefusalTests
{
    [Fact]
    public async Task ARefusedSave_IsABadRequest_WithTheReasonAsAMessage()
    {
        var service = new Mock<ISettingsPropertyService>();
        service.Setup(x => x.SaveValuesAsync(It.IsAny<Dictionary<string, object>>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ThrowsAsync(new PlatformException("The reason"));

        var result = await new SettingsV2Controller(service.Object, userManager: null).SaveGlobalValues(new SettingValues { ["A"] = "value" });

        result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeEquivalentTo(new { message = "The reason" });
    }
}
