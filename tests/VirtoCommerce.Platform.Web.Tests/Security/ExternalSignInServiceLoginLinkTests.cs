using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Security.PlatformWebMockHelper;
using CachePlatformWebMockHelper = VirtoCommerce.Platform.Web.Tests.Cache.PlatformWebMockHelper;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// The first external sign-in of an existing platform user links the provider to that user. The link must
/// survive the rest of the sign-in: the user is saved again (last login date), and the login diff in
/// <see cref="CustomUserManager.UpdateAsync"/> removes every stored login the saved instance does not carry.
/// Saving the stale copy found by name, before the link was added, removed the link and, with it, changed
/// the security stamp, so the cookie issued by this very sign-in was rejected on its next validation.
/// </summary>
public class ExternalSignInServiceLoginLinkTests
{
    private const string Provider = "AzureAD";
    private const string ProviderKey = "external-key";
    private const string UserName = "b2badmin@test.com";

    private readonly ApplicationUser _storedUser = new() { Id = "user-1", UserName = UserName };
    private readonly List<UserLoginInfo> _storedLogins = [];
    private readonly Mock<IUserStore<ApplicationUser>> _storeMock = new();
    private readonly Mock<IUserLoginStore<ApplicationUser>> _loginStoreMock;

    public ExternalSignInServiceLoginLinkTests()
    {
        _loginStoreMock = _storeMock.As<IUserLoginStore<ApplicationUser>>();
    }

    [Fact]
    public async Task SignInAsync_ExistingUserNotYetLinked_KeepsTheNewLogin()
    {
        // Arrange
        var service = CreateService();

        // Act
        var result = await service.SignInAsync();

        // Assert
        result.Success.Should().BeTrue();
        _storedLogins.Should().ContainSingle(x => x.LoginProvider == Provider && x.ProviderKey == ProviderKey);
        _loginStoreMock.Verify(
            x => x.RemoveLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task SignInAsync_ExistingUserNotYetLinked_SavesTheLastLoginDate()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SignInAsync();

        // Assert
        _storedUser.LastLoginDate.Should().NotBeNull();
    }

    private ExternalSignInService CreateService()
    {
        _storeMock
            .Setup(x => x.FindByIdAsync(_storedUser.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_storedUser);
        _storeMock
            .Setup(x => x.FindByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(_storedUser);
        _storeMock
            .Setup(x => x.GetUserIdAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationUser user, CancellationToken _) => user.Id);

        var userManager = SecurityMockHelper.TestCustomUserManager(
            _storeMock,
            platformMemoryCache: CachePlatformWebMockHelper.MemoryCacheMockHelper.GetPlatformMemoryCache(),
            eventPublisher: new EventPublisherStub());

        // A stateful login store, set up after the helper so these setups win over its empty GetLoginsAsync.
        _loginStoreMock
            .Setup(x => x.GetLoginsAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _storedLogins.ToList());
        _loginStoreMock
            .Setup(x => x.FindByLoginAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string loginProvider, string providerKey, CancellationToken _) =>
                _storedLogins.Any(x => x.LoginProvider == loginProvider && x.ProviderKey == providerKey) ? _storedUser : null);
        _loginStoreMock
            .Setup(x => x.AddLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<UserLoginInfo>(), It.IsAny<CancellationToken>()))
            .Callback((ApplicationUser _, UserLoginInfo login, CancellationToken _) => _storedLogins.Add(login))
            .Returns(Task.CompletedTask);
        _loginStoreMock
            .Setup(x => x.RemoveLoginAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((ApplicationUser _, string loginProvider, string providerKey, CancellationToken _) =>
                _storedLogins.RemoveAll(x => x.LoginProvider == loginProvider && x.ProviderKey == providerKey))
            .Returns(Task.CompletedTask);

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, ProviderKey),
            new Claim(ClaimTypes.Name, UserName),
            new Claim(ClaimTypes.Email, UserName),
        ], Provider));
        var loginInfo = new ExternalLoginInfo(principal, Provider, ProviderKey, "Azure AD");

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            null, null, null, null);
        signInManager.Setup(x => x.GetExternalLoginInfoAsync(It.IsAny<string>())).ReturnsAsync(loginInfo);
        signInManager
            .Setup(x => x.ExternalLoginSignInAsync(Provider, ProviderKey, It.IsAny<bool>(), true))
            .ReturnsAsync(SignInResult.Success);

        var provider = new Mock<IExternalSignInProvider>();
        provider.Setup(x => x.GetUserName(It.IsAny<ExternalLoginInfo>())).Returns(UserName);
        provider.Setup(x => x.GetEmail(It.IsAny<ExternalLoginInfo>())).Returns(UserName);

        var providerConfig = new ExternalSignInProviderConfiguration
        {
            AuthenticationType = Provider,
            Provider = provider.Object,
        };

        return new ExternalSignInService(
            signInManager.Object,
            new EventPublisherStub(),
            Options.Create(new IdentityOptions()),
            Mock.Of<ISettingsManager>(),
            [providerConfig],
            []);
    }
}
