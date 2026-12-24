using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Security.PlatformWebMockHelper;

namespace VirtoCommerce.Platform.Web.Tests.Security
{
    /// <summary>
    /// A password cannot be set, changed or reset for a user whose Password sign-in method is disabled (VCST-7360).
    /// </summary>
    public class CustomUserManagerSignInMethodsTests
    {
        private const string NewPassword = "Qwerty123!";

        private readonly Mock<IUserSignInMethodValidator> _validator = new() { CallBase = true };
        private readonly EventPublisherStub _eventPublisher = new();

        [Fact]
        public async Task ResetPassword_WhenPasswordSignInIsDisabled_FailsAndKeepsThePassword()
        {
            // Arrange
            var user = CreateUser("old-hash");
            var userManager = CreateUserManager(user, passwordAllowed: false);
            var token = await userManager.GeneratePasswordResetTokenAsync(user);

            // Act
            var result = await userManager.ResetPasswordAsync(user, token, NewPassword);

            // Assert
            ShouldBePasswordSignInDisabled(result);
            user.PasswordHash.Should().Be("old-hash");
            _eventPublisher.Events.Should().BeEmpty();
        }

        [Fact]
        public async Task ResetPassword_WhenPasswordSignInIsEnabled_ResetsThePassword()
        {
            // Arrange
            var user = CreateUser("old-hash");
            var userManager = CreateUserManager(user, passwordAllowed: true);
            var token = await userManager.GeneratePasswordResetTokenAsync(user);

            // Act
            var result = await userManager.ResetPasswordAsync(user, token, NewPassword);

            // Assert
            result.Succeeded.Should().BeTrue();
            user.PasswordHash.Should().NotBe("old-hash");
            _eventPublisher.Events.Should().ContainSingle(x => x is UserResetPasswordEvent);
        }

        [Fact]
        public async Task ChangePassword_WhenPasswordSignInIsDisabled_FailsAndKeepsThePassword()
        {
            // Arrange
            var user = CreateUser("old-hash");
            var userManager = CreateUserManager(user, passwordAllowed: false);

            // Act
            var result = await userManager.ChangePasswordAsync(user, "current_pass", NewPassword);

            // Assert
            ShouldBePasswordSignInDisabled(result);
            user.PasswordHash.Should().Be("old-hash");
            _eventPublisher.Events.Should().BeEmpty();
        }

        [Fact]
        public async Task ChangePassword_WhenPasswordSignInIsEnabled_ChangesThePassword()
        {
            // Arrange
            var user = CreateUser("old-hash");
            var userManager = CreateUserManager(user, passwordAllowed: true);

            // Act
            var result = await userManager.ChangePasswordAsync(user, "current_pass", NewPassword);

            // Assert
            result.Succeeded.Should().BeTrue();
            user.PasswordHash.Should().NotBe("old-hash");
            _eventPublisher.Events.Should().ContainSingle(x => x is UserChangedPasswordEvent);
        }

        [Fact]
        public async Task AddPassword_WhenPasswordSignInIsDisabled_FailsAndSetsNoPassword()
        {
            // Arrange
            var user = CreateUser(passwordHash: null);
            var userManager = CreateUserManager(user, passwordAllowed: false);

            // Act
            var result = await userManager.AddPasswordAsync(user, NewPassword);

            // Assert
            ShouldBePasswordSignInDisabled(result);
            user.PasswordHash.Should().BeNull();
            _eventPublisher.Events.Should().BeEmpty();
        }

        [Fact]
        public async Task AddPassword_WhenPasswordSignInIsEnabled_SetsThePassword()
        {
            // Arrange
            var user = CreateUser(passwordHash: null);
            var userManager = CreateUserManager(user, passwordAllowed: true);

            // Act
            var result = await userManager.AddPasswordAsync(user, NewPassword);

            // Assert
            result.Succeeded.Should().BeTrue();
            user.PasswordHash.Should().NotBeNull();
        }

        [Fact]
        public async Task CreateWithPassword_WhenPasswordSignInIsOffForTheAccountType_FailsAndCreatesNothing()
        {
            // Arrange: a new account has no setting of its own, so the defaults of its account type decide
            var user = new ApplicationUser { Id = "new-user", UserName = "new-user", UserType = "Manager" };
            var userManager = CreateUserManager(CreateUser(passwordHash: null), passwordAllowed: false);

            // Act
            var result = await userManager.CreateAsync(user, NewPassword);

            // Assert
            ShouldBePasswordSignInDisabled(result);
            user.PasswordHash.Should().BeNull();
        }

        [Fact]
        public async Task ChangePassword_AsksTheValidatorAboutTheConfiguredPasswordMethod()
        {
            // Arrange
            var user = CreateUser("old-hash");
            var userManager = CreateUserManager(user, passwordAllowed: false, passwordAuthenticationType: "CustomPassword");

            // Act
            var result = await userManager.ChangePasswordAsync(user, "current_pass", NewPassword);

            // Assert
            ShouldBePasswordSignInDisabled(result);
            _validator.Verify(x => x.IsAllowedAsync(user, "CustomPassword"), Times.Once);
        }

        private static ApplicationUser CreateUser(string passwordHash)
        {
            return new ApplicationUser { Id = "user-1", UserName = "user-1", PasswordHash = passwordHash };
        }

        private static void ShouldBePasswordSignInDisabled(IdentityResult result)
        {
            result.Succeeded.Should().BeFalse();
            result.Errors.Should().ContainSingle().Which.Code.Should().Be("PasswordSignInDisabled");
        }

        private CustomUserManager CreateUserManager(ApplicationUser user, bool passwordAllowed, string passwordAuthenticationType = null)
        {
            var passwordLoginOptions = new PasswordLoginOptions();
            if (passwordAuthenticationType != null)
            {
                passwordLoginOptions.AuthenticationType = passwordAuthenticationType;
            }

            _validator
                .Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), passwordLoginOptions.AuthenticationType))
                .ReturnsAsync(passwordAllowed);

            var services = new ServiceCollection()
                .AddSingleton(_validator.Object)
                .AddSingleton(Options.Create(passwordLoginOptions))
                .BuildServiceProvider();

            var userStoreMock = new Mock<IUserStore<ApplicationUser>>();
            userStoreMock.Setup(x => x.FindByIdAsync(user.Id, CancellationToken.None)).ReturnsAsync(user.CloneTyped());

            var userManager = SecurityMockHelper.TestCustomUserManager(userStoreMock, eventPublisher: _eventPublisher, services: services);
            userManager.RegisterTokenProvider("Static", new StaticTokenProvider());
            userManager.Options.Tokens.PasswordResetTokenProvider = "Static";

            return userManager;
        }
    }
}
