using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.SignInMethods;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class SignInMethodServiceTests
{
    private readonly ApplicationUser _user = new() { Id = "user-id" };

    [Fact]
    public async Task GetSignInMethodsAsync_Should_OrderByPriorityThenDisplayName()
    {
        // Arrange
        var provider = CreateProvider(
            CreateMethod("Google", priority: 1),
            CreateMethod("Password", priority: 10),
            CreateMethod("Facebook", priority: 1));

        var service = new SignInMethodService([provider.Object]);

        // Act
        var result = await service.GetSignInMethodsAsync(_user);

        // Assert
        result.Select(x => x.Name).Should().Equal("Password", "Facebook", "Google");
    }

    [Fact]
    public async Task DeleteKeyAsync_Should_Fail_When_KeyIsLastOne()
    {
        // Arrange
        var provider = CreateProvider(CreateMethod("Password", keyIds: ["password"]), CreateMethod("Google"));
        var service = new SignInMethodService([provider.Object]);

        // Act
        var result = await service.DeleteKeyAsync(_user, "Password", "password");

        // Assert
        result.Succeeded.Should().BeFalse();
        provider.Verify(x => x.DeleteKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task DeleteKeyAsync_Should_CountKeysOfAllProviders()
    {
        // Arrange
        var passwordProvider = CreateProvider(CreateMethod("Password", keyIds: ["password"]));
        var passkeyProvider = CreateProvider(CreateMethod("Passkey", keyIds: ["passkey-1"]));

        passwordProvider
            .Setup(x => x.DeleteKeyAsync(_user, "Password", "password"))
            .ReturnsAsync(IdentityResult.Success);

        var service = new SignInMethodService([passwordProvider.Object, passkeyProvider.Object]);

        // Act
        var result = await service.DeleteKeyAsync(_user, "Password", "password");

        // Assert
        result.Succeeded.Should().BeTrue();
        passwordProvider.Verify(x => x.DeleteKeyAsync(_user, "Password", "password"), Times.Once);
        passkeyProvider.Verify(x => x.DeleteKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    // VCST-7360 review: a key of a disabled method does not let the user sign in, so it does not count
    [Fact]
    public async Task DeleteKeyAsync_Should_Fail_When_KeyIsLastOfAnEnabledMethod()
    {
        // Arrange
        var provider = CreateProvider(CreateMethod("Password", keyIds: ["password"]), CreateMethod("Passkey", keyIds: ["passkey-1", "passkey-2"]));
        var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
        validator.Setup(x => x.IsAllowedAsync(_user, "Password")).ReturnsAsync(true);
        validator.Setup(x => x.IsAllowedAsync(_user, "Passkey")).ReturnsAsync(false);
        var service = new SignInMethodService([provider.Object], validator.Object);

        // Act
        var result = await service.DeleteKeyAsync(_user, "Password", "password");

        // Assert
        result.Succeeded.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.Code.Should().Be(SignInMethodErrorDescriber.LastSignInKey().Code);
        provider.Verify(x => x.DeleteKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task DeleteKeyAsync_Should_AllowKeyOfADisabledMethod_When_AnEnabledKeyRemains()
    {
        // Arrange
        var provider = CreateProvider(CreateMethod("Password", keyIds: ["password"]), CreateMethod("Passkey", keyIds: ["passkey-1"]));
        provider.Setup(x => x.DeleteKeyAsync(_user, "Passkey", "passkey-1")).ReturnsAsync(IdentityResult.Success);
        var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
        validator.Setup(x => x.IsAllowedAsync(_user, "Password")).ReturnsAsync(true);
        validator.Setup(x => x.IsAllowedAsync(_user, "Passkey")).ReturnsAsync(false);
        var service = new SignInMethodService([provider.Object], validator.Object);

        // Act
        var result = await service.DeleteKeyAsync(_user, "Passkey", "passkey-1");

        // Assert
        result.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteKeyAsync_Should_PassRegisteredMethodName_When_RequestedNameDiffersInCase()
    {
        // Arrange
        var provider = CreateProvider(CreateMethod("Password", keyIds: ["password"]), CreateMethod("Google", keyIds: ["google-key"]));

        provider
            .Setup(x => x.DeleteKeyAsync(_user, "Google", "google-key"))
            .ReturnsAsync(IdentityResult.Success);

        var service = new SignInMethodService([provider.Object]);

        // Act
        var result = await service.DeleteKeyAsync(_user, "google", "google-key");

        // Assert
        result.Succeeded.Should().BeTrue();
        provider.Verify(x => x.DeleteKeyAsync(_user, "Google", "google-key"), Times.Once);
    }

    [Fact]
    public async Task DeleteKeyAsync_Should_Fail_When_KeyBelongsToAnotherMethod()
    {
        // Arrange
        var provider = CreateProvider(CreateMethod("Password", keyIds: ["password"]), CreateMethod("Google", keyIds: ["google-key"]));
        var service = new SignInMethodService([provider.Object]);

        // Act
        var result = await service.DeleteKeyAsync(_user, "Password", "google-key");

        // Assert
        result.Succeeded.Should().BeFalse();
        provider.Verify(x => x.DeleteKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task RenameKeyAsync_Should_CallProviderThatOwnsKey()
    {
        // Arrange
        var passwordProvider = CreateProvider(CreateMethod("Password", keyIds: ["password"]));
        var passkeyProvider = CreateProvider(CreateMethod("Passkey", keyIds: ["passkey-1"]));

        passkeyProvider
            .Setup(x => x.RenameKeyAsync(_user, "Passkey", "passkey-1", "Laptop"))
            .ReturnsAsync(IdentityResult.Success);

        var service = new SignInMethodService([passwordProvider.Object, passkeyProvider.Object]);

        // Act
        var result = await service.RenameKeyAsync(_user, "passkey", "passkey-1", "Laptop");

        // Assert
        result.Succeeded.Should().BeTrue();
        passkeyProvider.Verify(x => x.RenameKeyAsync(_user, "Passkey", "passkey-1", "Laptop"), Times.Once);
        passwordProvider.Verify(x => x.RenameKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetSignInMethodsAsync_Should_MarkMethodsTheValidatorRefuses_AsInactive_WithoutNewKeys()
    {
        // Arrange
        var password = CreateMethod("Password");
        password.CanCreateKey = true;
        var provider = CreateProvider(password, CreateMethod("Google"));
        var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
        validator.Setup(x => x.IsAllowedAsync(_user, "Password")).ReturnsAsync(false);
        validator.Setup(x => x.IsAllowedAsync(_user, "Google")).ReturnsAsync(true);

        var service = new SignInMethodService([provider.Object], validator.Object);

        // Act
        var result = await service.GetSignInMethodsAsync(_user);

        // Assert
        result.Single(x => x.Name == "Password").Should().Match<SignInMethod>(x => !x.IsActive && !x.CanCreateKey);
        result.Single(x => x.Name == "Google").IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveUserKeyAsync_Should_RemoveTheLastKey()
    {
        // Arrange
        var google = CreateMethod("Google", keyIds: ["google-key"]);
        google.CanDeleteKey = true;
        var provider = CreateProvider(google);
        provider.Setup(x => x.DeleteKeyAsync(_user, "Google", "google-key")).ReturnsAsync(IdentityResult.Success);

        var service = new SignInMethodService([provider.Object]);

        // Act
        var result = await service.RemoveUserKeyAsync(_user, "Google", "google-key");

        // Assert
        result.Succeeded.Should().BeTrue();
        provider.Verify(x => x.DeleteKeyAsync(_user, "Google", "google-key"), Times.Once);
    }

    [Fact]
    public async Task UserSignInMethodValidator_Should_AllowMethodsWithoutStoredScheme()
    {
        // Arrange
        var schemes = new Mock<IUserAuthenticationService>();
        schemes.Setup(x => x.GetUserSchemesAsync(_user.Id, It.IsAny<bool>())).ReturnsAsync([new UserAuthenticationScheme { Name = "password", IsActive = false }]);
        var validator = new UserSignInMethodValidator(schemes.Object);

        // Act & Assert
        (await validator.IsAllowedAsync(_user, "Password")).Should().BeFalse();
        (await validator.IsAllowedAsync(_user, "AzureAD")).Should().BeTrue();
    }

    private static Mock<ISignInMethodProvider> CreateProvider(params SignInMethod[] signInMethods)
    {
        var provider = new Mock<ISignInMethodProvider>();

        provider
            .Setup(x => x.GetSignInMethodsAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync(signInMethods);

        return provider;
    }

    private static SignInMethod CreateMethod(string name, int priority = 0, string[] keyIds = null)
    {
        return new SignInMethod
        {
            Name = name,
            DisplayName = name,
            Priority = priority,
            Keys = (keyIds ?? []).Select(id => new SignInKey { Id = id }).ToList(),
        };
    }
}
