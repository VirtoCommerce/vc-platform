using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.ExternalSignIn;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// VCST-7360: an external provider can be disabled for an account, and an employee account the provider creates signs
/// in with the provider only (its Password method is disabled).
/// </summary>
public class ExternalSignInServiceSignInMethodsTests
{
    private const string Provider = "AzureAD";

    private readonly Mock<UserManager<ApplicationUser>> _userManager = new(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
    private readonly Mock<IUserSignInMethodValidator> _validator = new() { CallBase = true };
    private readonly Mock<IUserAuthenticationService> _authenticationService = new();
    private readonly Mock<ISettingsManager> _settingsManager = new();
    private ApplicationUser _createdUser;

    [Theory]
    [InlineData("Manager", true)]
    [InlineData("Customer", false)]
    public async Task SignInAsync_NewUser_DisablesPasswordForEmployeesOnly(string userType, bool passwordDisabled)
    {
        _validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(true);
        var service = CreateService(existingUser: null, userType);

        var result = await service.SignInAsync();

        result.Success.Should().BeTrue();
        _authenticationService.Verify(
            x => x.SaveUserSchemesAsync(_createdUser.Id, It.Is<IList<UserAuthenticationScheme>>(s => s.Single().Name == "Password" && !s.Single().IsActive), It.IsAny<IList<string>>()),
            passwordDisabled ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task SignInAsync_ProviderDisabledForUser_RefusesAndDoesNotLinkTheLogin()
    {
        var existing = new ApplicationUser { Id = "user-1", UserName = "staff@example.com", UserType = "Manager" };
        _validator.Setup(x => x.IsAllowedAsync(It.Is<ApplicationUser>(u => u.Id == existing.Id), Provider)).ReturnsAsync(false);
        var service = CreateService(existing, "Manager");

        var result = await service.SignInAsync();

        result.Success.Should().BeFalse();
        _userManager.Verify(x => x.AddLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<UserLoginInfo>()), Times.Never);
    }

    // VCST-7360 review: an account the provider could never sign in to is not created
    [Fact]
    public async Task SignInAsync_NewUser_ProviderDisabledByDefault_CreatesNoAccount()
    {
        _validator.Setup(x => x.IsActiveByDefault(It.IsAny<ApplicationUser>(), Provider)).Returns(false);
        var service = CreateService(existingUser: null, "Manager");

        var result = await service.SignInAsync();

        result.Success.Should().BeFalse();
        _userManager.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never);
        _userManager.Verify(x => x.AddLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<UserLoginInfo>()), Times.Never);
        _validator.Verify(x => x.IsActiveByDefault(It.Is<ApplicationUser>(u => u.UserType == "Manager"), Provider), Times.Once);
    }

    [Fact]
    public async Task SignInAsync_NewUser_PasswordDisabledByDefault_KeepsTheDefault()
    {
        _validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(true);
        _validator.Setup(x => x.IsActiveByDefault(It.IsAny<ApplicationUser>(), "Password")).Returns(false);
        var service = CreateService(existingUser: null, "Manager");

        var result = await service.SignInAsync();

        result.Success.Should().BeTrue();
        _authenticationService.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never);
    }

    // VCST-7360 review: a user builder can save data of its own (xAPI saves a contact), so it does not run for an
    // account that will not be created, and neither does the account types setting change
    [Fact]
    public async Task SignInAsync_NewUser_ProviderDisabledByDefault_RunsNoUserBuilderAndSavesNoSetting()
    {
        _validator.Setup(x => x.IsActiveByDefault(It.IsAny<ApplicationUser>(), Provider)).Returns(false);
        var builder = new Mock<IExternalSignInUserBuilder>();
        var service = CreateService(existingUser: null, "Partner", builder.Object);

        var result = await service.SignInAsync();

        result.Success.Should().BeFalse();
        builder.Verify(x => x.BuildNewUser(It.IsAny<ApplicationUser>(), It.IsAny<ExternalLoginInfo>()), Times.Never);
        _settingsManager.Verify(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()), Times.Never);
    }

    [Fact]
    public async Task SignInAsync_NewUser_BuilderChangesTheAccountTypeToOneWithTheProviderOff_CreatesNoAccount()
    {
        _validator.Setup(x => x.IsActiveByDefault(It.Is<ApplicationUser>(u => u.UserType == "Customer"), Provider)).Returns(false);
        var builder = new Mock<IExternalSignInUserBuilder>();
        builder
            .Setup(x => x.BuildNewUser(It.IsAny<ApplicationUser>(), It.IsAny<ExternalLoginInfo>()))
            .Callback((ApplicationUser user, ExternalLoginInfo _) => user.UserType = "Customer")
            .Returns(Task.CompletedTask);
        var service = CreateService(existingUser: null, "Manager", builder.Object);

        var result = await service.SignInAsync();

        result.Success.Should().BeFalse();
        _userManager.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never);
    }

    [Fact]
    public async Task SignInAsync_NewUser_ProviderOn_RunsTheBuildersAndAddsTheNewAccountType()
    {
        _validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(true);
        var builder = new Mock<IExternalSignInUserBuilder>();
        var service = CreateService(existingUser: null, "Partner", builder.Object);

        var result = await service.SignInAsync();

        result.Success.Should().BeTrue();
        builder.Verify(x => x.BuildNewUser(It.Is<ApplicationUser>(u => u.UserType == "Partner"), It.IsAny<ExternalLoginInfo>()), Times.Once);
        _settingsManager.Verify(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()), Times.Once);
    }

    private ExternalSignInService CreateService(ApplicationUser existingUser, string userType, params IExternalSignInUserBuilder[] userBuilders)
    {
        _userManager.Setup(x => x.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);
        _userManager.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(existingUser);
        _userManager
            .Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
            .Callback((ApplicationUser user) =>
            {
                user.Id = "new-user";
                _createdUser = user;
            })
            .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(() => _createdUser ?? existingUser);
        _userManager.Setup(x => x.AddLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<UserLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "external-key"),
            new Claim(ClaimTypes.Name, "staff@example.com"),
            new Claim(ClaimTypes.Email, "staff@example.com"),
        ], Provider));
        var loginInfo = new ExternalLoginInfo(principal, Provider, "external-key", "Microsoft Entra ID")
        {
            AuthenticationProperties = new AuthenticationProperties(),
        };

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            _userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null, null, null, null);
        signInManager.Setup(x => x.GetExternalLoginInfoAsync(It.IsAny<string>())).ReturnsAsync(loginInfo);
        signInManager
            .Setup(x => x.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), true))
            .ReturnsAsync(SignInResult.Success);

        var services = new ServiceCollection()
            .AddSingleton(_validator.Object)
            .AddSingleton(_authenticationService.Object)
            .AddSingleton(Options.Create(new PasswordLoginOptions()))
            .BuildServiceProvider();
        signInManager.Object.Context = new DefaultHttpContext { RequestServices = services };

        var provider = new Mock<IExternalSignInProvider>();
        provider.Setup(x => x.GetUserName(It.IsAny<ExternalLoginInfo>())).Returns("staff@example.com");
        provider.Setup(x => x.GetEmail(It.IsAny<ExternalLoginInfo>())).Returns("staff@example.com");
        provider.SetupGet(x => x.AllowCreateNewUser).Returns(true);
        provider.Setup(x => x.GetUserType()).Returns(userType);
        provider.Setup(x => x.GetUserRoles()).Returns([]);

        var settingsManager = _settingsManager;
        settingsManager
            .Setup(x => x.GetObjectSettingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string name, string _, string _) =>
            {
                var descriptor = PlatformConstants.Settings.Security.AllSettings.FirstOrDefault(x => x.Name == name);
                return descriptor == null ? null : new ObjectSettingEntry(descriptor);
            });

        return new ExternalSignInService(
            signInManager.Object,
            Mock.Of<IEventPublisher>(),
            Options.Create(new IdentityOptions()),
            settingsManager.Object,
            [new ExternalSignInProviderConfiguration { AuthenticationType = Provider, Provider = provider.Object }],
            userBuilders);
    }
}
