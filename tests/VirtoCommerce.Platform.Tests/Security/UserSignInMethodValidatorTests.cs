using System.Collections.Generic;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
        _authenticationService.Setup(x => x.GetUserSchemesAsync(It.IsAny<string>(), It.IsAny<bool>())).ReturnsAsync(() => _schemes);
    }

    private UserSignInMethodValidator CreateValidator(SignInMethodDefaultsOptions defaults = null)
    {
        // as the platform does after binding: account types and method names are case-insensitive
        defaults ??= _defaults;
        new SignInMethodDefaultsPostConfigure().PostConfigure(Options.DefaultName, defaults);

        return new UserSignInMethodValidator(_authenticationService.Object, Options.Create(defaults));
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
    public void PostConfigure_BoundFromConfiguration_LooksUpWithoutCase()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["SignInMethodDefaults:Manager:Password"] = "false",
                ["SignInMethodDefaults:*:Passkey"] = "false",
            })
            .Build();
        var options = new ServiceCollection()
            .Configure<SignInMethodDefaultsOptions>(x => configuration.GetSection(SignInMethodDefaultsOptions.SectionName).Bind(x.AccountTypes))
            .AddSingleton<IPostConfigureOptions<SignInMethodDefaultsOptions>, SignInMethodDefaultsPostConfigure>()
            .BuildServiceProvider()
            .GetRequiredService<IOptions<SignInMethodDefaultsOptions>>()
            .Value;

        options.GetValue("MANAGER", "password").Should().BeFalse();
        options.GetValue("customer", "PASSKEY").Should().BeFalse();
        options.GetValue("Customer", "Password").Should().BeNull();
        options.GetValue(null, "Password").Should().BeNull();
    }

    // VCST-7360 review: an account without a type is a customer for the authorizer and on create, so for the defaults too
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GetValue_EmptyAccountType_IsLookedUpAsCustomer(string accountType)
    {
        var options = new SignInMethodDefaultsOptions
        {
            AccountTypes =
            {
                ["Customer"] = new Dictionary<string, bool> { ["Password"] = false },
                ["*"] = new Dictionary<string, bool> { ["Password"] = true, ["Passkey"] = false },
            },
        };

        options.GetValue(accountType, "Password").Should().BeFalse();
        options.GetValue(accountType, "Passkey").Should().BeFalse("\"*\" still applies to methods Customer does not set");
        options.GetValue(accountType, "Google").Should().BeNull();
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

    // VCST-7360 security review: every sign-in asks GetDenialReasonAsync, so a subclass that adds a rule in IsAllowedAsync,
    // the documented seam, must refuse the sign-in too, not only show the method as off
    [Fact]
    public async Task GetDenialReasonAsync_SubclassRefusingInIsAllowedAsync_RefusesTheSignIn()
    {
        var user = new ApplicationUser { Id = "user-id", UserType = "Customer" };
        var validator = new OnlyAzureAdValidator(_authenticationService.Object);

        (await validator.GetDenialReasonAsync(user, "Password")).Should().Be(SignInFailureReason.SignInMethodDisabled);
        (await validator.GetDenialReasonAsync(user, "AzureAD")).Should().BeNull();
    }

    [Fact]
    public async Task GetDenialReasonAsync_SubclassAllowingInIsAllowedAsync_KeepsTheStoredSetting()
    {
        var user = new ApplicationUser { Id = "user-id", UserType = "Customer" };
        _schemes.Add(new UserAuthenticationScheme { UserId = user.Id, Name = "AzureAD", IsActive = false });
        var validator = new OnlyAzureAdValidator(_authenticationService.Object);

        (await validator.GetDenialReasonAsync(user, "AzureAD")).Should().Be(SignInFailureReason.SignInMethodDisabled);
    }

    private sealed class OnlyAzureAdValidator(IUserAuthenticationService service) : UserSignInMethodValidator(service)
    {
        public override async Task<bool> IsAllowedAsync(ApplicationUser user, string signInMethodName)
        {
            return signInMethodName == "AzureAD" && await base.IsAllowedAsync(user, signInMethodName);
        }
    }
}
