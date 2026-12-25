using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Web.Controllers.Api;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api
{
    public class SettingControllerValuesTests
    {
        private const string SettingName = "Test.Setting";

        [Fact]
        public async Task UpdateAsync_RefusedSave_IsABadRequestWithTheReason()
        {
            var settingsManager = new Mock<ISettingsManager>();
            settingsManager.Setup(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>())).ThrowsAsync(new PlatformException("The reason"));
            var controller = new SettingController(settingsManager.Object, Mock.Of<ISettingsSearchService>());

            var result = await controller.UpdateAsync([new ObjectSettingEntry { Name = SettingName }]);

            result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeEquivalentTo(new { message = "The reason" });
        }

        [Fact]
        public async Task GetArrayAsync_SecureStringWithoutSettingQuery_Forbidden()
        {
            var controller = CreateController(SettingValueType.SecureString, "secret-value", canQuerySettings: false);

            var result = await controller.GetArrayAsync(SettingName);

            result.Result.Should().BeOfType<ForbidResult>();
        }

        [Fact]
        public async Task GetArrayAsync_SecureStringWithSettingQuery_ReturnsMask()
        {
            // Settings read permission lets the caller ask, but a secure value never leaves the platform
            var controller = CreateController(SettingValueType.SecureString, "secret-value", canQuerySettings: true);

            var result = await controller.GetArrayAsync(SettingName);

            result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeEquivalentTo(new object[] { SecureSettingValues.Mask });
        }

        [Theory]
        [InlineData("")]
        [InlineData(null)]
        public async Task GetArrayAsync_SecureStringWithoutValue_StaysEmpty(string value)
        {
            // an unset secret reads empty here too, as in the other settings responses
            var controller = CreateController(SettingValueType.SecureString, value, canQuerySettings: true, defaultValue: "");

            var result = await controller.GetArrayAsync(SettingName);

            result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeEquivalentTo(new object[] { "" });
        }

        [Theory]
        [InlineData(SettingValueType.ShortText, "en-US")]
        [InlineData(SettingValueType.PositiveInteger, 100)]
        public async Task GetArrayAsync_OtherTypesWithoutSettingQuery_ReturnsValue(SettingValueType valueType, object value)
        {
            var controller = CreateController(valueType, value, canQuerySettings: false);

            var result = await controller.GetArrayAsync(SettingName);

            result.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeEquivalentTo(new[] { value });
        }

        private static SettingController CreateController(SettingValueType valueType, object value, bool canQuerySettings, object defaultValue = null)
        {
            var setting = new ObjectSettingEntry { Name = SettingName, ValueType = valueType, Value = value, DefaultValue = defaultValue };

            var settingsManager = new Mock<ISettingsManager>();
            settingsManager.Setup(x => x.GetObjectSettingAsync(SettingName, null, null)).ReturnsAsync(setting);

            var authorizationService = new Mock<IAuthorizationService>();
            authorizationService
                .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), PlatformConstants.Security.Permissions.SettingQuery))
                .ReturnsAsync(canQuerySettings ? AuthorizationResult.Success() : AuthorizationResult.Failed());

            var services = new ServiceCollection()
                .AddSingleton(authorizationService.Object)
                .BuildServiceProvider();

            return new SettingController(settingsManager.Object, Mock.Of<ISettingsSearchService>())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { RequestServices = services, User = new ClaimsPrincipal(new ClaimsIdentity("test")) },
                },
            };
        }
    }
}
