using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// The default roles of a user created at an external sign-in are added once each, in any case: role names are
/// case-insensitive, and adding "Operator" and "operator" would add one role twice and fail.
/// </summary>
public class ExternalSignInServiceDefaultRolesTests
{
    [Fact]
    public async Task SignInAsync_NewUser_DefaultRolesInAnotherCase_AreAddedOnce()
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.Setup(x => x.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);
        userManager.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);
        ApplicationUser createdUser = null;
        userManager
            .Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
            .Callback((ApplicationUser user) => createdUser = user)
            .ReturnsAsync(IdentityResult.Success);
        // The sign-in reads the user again after linking the external login
        userManager.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(() => createdUser);
        userManager.Setup(x => x.AddLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<UserLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
        IEnumerable<string> addedRoles = null;
        userManager
            .Setup(x => x.AddToRolesAsync(It.IsAny<ApplicationUser>(), It.IsAny<IEnumerable<string>>()))
            .Callback((ApplicationUser _, IEnumerable<string> roles) => addedRoles = roles.ToList())
            .ReturnsAsync(IdentityResult.Success);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "external-key"),
            new Claim(ClaimTypes.Name, "new.user@example.com"),
            new Claim(ClaimTypes.Email, "new.user@example.com"),
        ], "AzureAD"));
        var loginInfo = new ExternalLoginInfo(principal, "AzureAD", "external-key", "Azure AD")
        {
            AuthenticationProperties = new AuthenticationProperties(),
        };

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null, null, null, null);
        signInManager.Setup(x => x.GetExternalLoginInfoAsync(It.IsAny<string>())).ReturnsAsync(loginInfo);
        signInManager
            .Setup(x => x.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), true))
            .ReturnsAsync(SignInResult.Success);

        var provider = new Mock<IExternalSignInProvider>();
        provider.Setup(x => x.GetUserName(It.IsAny<ExternalLoginInfo>())).Returns("new.user@example.com");
        provider.Setup(x => x.GetEmail(It.IsAny<ExternalLoginInfo>())).Returns("new.user@example.com");
        provider.SetupGet(x => x.AllowCreateNewUser).Returns(true);
        provider.Setup(x => x.GetUserType()).Returns("Customer");
        provider.Setup(x => x.GetUserRoles()).Returns(["Operator", "operator", "Catalog viewer"]);

        var settingsManager = new Mock<ISettingsManager>();
        settingsManager
            .Setup(x => x.GetObjectSettingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string name, string _, string _) =>
            {
                var descriptor = PlatformConstants.Settings.Security.AllSettings.FirstOrDefault(x => x.Name == name);
                return descriptor == null ? null : new ObjectSettingEntry(descriptor);
            });

        var service = new ExternalSignInService(
            signInManager.Object,
            Mock.Of<IEventPublisher>(),
            Options.Create(new IdentityOptions()),
            settingsManager.Object,
            [new ExternalSignInProviderConfiguration { AuthenticationType = "AzureAD", Provider = provider.Object }],
            []);

        await service.SignInAsync();

        addedRoles.Should().BeEquivalentTo("Operator", "Catalog viewer");
    }
}
