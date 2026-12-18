using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.SignInMethods;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class UserSignInMethodValidatorTests
{
    private readonly Mock<IUserAuthenticationService> _authenticationService = new();
    private readonly List<UserAuthenticationScheme> _schemes = [];

    private readonly SignInMethodDefaultsOptions _defaults = new()
    {
        AccountTypes =
        {
            ["Manager"] = new Dictionary<string, bool> { ["Password"] = false, ["AzureAD"] = true },
            ["*"] = new Dictionary<string, bool> { ["Passkey"] = false },
        },
    };

    public UserSignInMethodValidatorTests()
    {
        _authenticationService.Setup(x => x.GetUserSchemesAsync(It.IsAny<string>())).ReturnsAsync(() => _schemes);
    }

    private UserSignInMethodValidator CreateValidator(SignInMethodDefaultsOptions defaults = null)
    {
        return new UserSignInMethodValidator(_authenticationService.Object, Options.Create(defaults ?? _defaults));
    }

    [Theory]
    [InlineData("Manager", "Password", false)]
    [InlineData("manager", "password", false)]
    [InlineData("Manager", "AzureAD", true)]
    [InlineData("Manager", "Passkey", false)]
    [InlineData("Manager", "Google", true)]
    [InlineData("Customer", "Password", true)]
    [InlineData("Customer", "Passkey", false)]
    [InlineData(null, "Passkey", false)]
    public void IsActiveByDefault_UsesTheAccountTypeThenAnyAccountType(string accountType, string method, bool expected)
    {
        var user = new ApplicationUser { Id = "user-id", UserType = accountType };

        CreateValidator().IsActiveByDefault(user, method).Should().Be(expected);
    }

    [Fact]
    public void IsActiveByDefault_Administrator_IsNotDisabledByDefaults()
    {
        var user = new ApplicationUser { Id = "admin-id", UserType = "Manager", IsAdministrator = true };

        CreateValidator().IsActiveByDefault(user, "Password").Should().BeTrue();
    }

    [Fact]
    public async Task GetDenialReasonAsync_WithoutDefaults_AllowsEveryMethod()
    {
        var user = new ApplicationUser { Id = "user-id", UserType = "Manager" };

        (await CreateValidator(new SignInMethodDefaultsOptions()).GetDenialReasonAsync(user, "Password")).Should().BeNull();
    }

    [Fact]
    public async Task GetDenialReasonAsync_DisabledByDefault_SaysSo()
    {
        var user = new ApplicationUser { Id = "user-id", UserType = "Manager" };
        var validator = CreateValidator();

        (await validator.GetDenialReasonAsync(user, "Password")).Should().Be(SignInFailureReason.SignInMethodDisabledByDefault);
        (await validator.IsAllowedAsync(user, "Password")).Should().BeFalse();
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, SignInFailureReason.SignInMethodDisabled)]
    public async Task GetDenialReasonAsync_SettingOfTheAccount_WinsOverTheDefault(bool isActive, string expectedReason)
    {
        var user = new ApplicationUser { Id = "user-id", UserType = "Manager" };
        _schemes.Add(new UserAuthenticationScheme { UserId = user.Id, Name = "password", IsActive = isActive });

        (await CreateValidator().GetDenialReasonAsync(user, "Password")).Should().Be(expectedReason);
    }
}
