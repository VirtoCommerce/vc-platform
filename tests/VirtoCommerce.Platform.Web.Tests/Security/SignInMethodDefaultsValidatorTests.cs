using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.SignInMethods;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class SignInMethodDefaultsValidatorTests
{
    private readonly Mock<ISignInMethodService> _signInMethodService = new();
    private readonly Mock<ILogger<SignInMethodDefaultsValidator>> _logger = new();

    public SignInMethodDefaultsValidatorTests()
    {
        _signInMethodService
            .Setup(x => x.GetSignInMethodsAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync([new SignInMethod { Name = "Password" }, new SignInMethod { Name = "AzureAD" }]);
    }

    private SignInMethodDefaultsValidator CreateValidator(Dictionary<string, Dictionary<string, bool>> accountTypes)
    {
        var services = new ServiceCollection().AddScoped(_ => _signInMethodService.Object).BuildServiceProvider();
        var options = new SignInMethodDefaultsOptions { AccountTypes = accountTypes };
        new SignInMethodDefaultsPostConfigure().PostConfigure(Options.DefaultName, options);

        return new SignInMethodDefaultsValidator(services.GetRequiredService<IServiceScopeFactory>(), Options.Create(options), _logger.Object);
    }

    [Fact]
    public async Task StartedAsync_WithoutDefaults_DoesNotReadTheMethods()
    {
        await CreateValidator([]).StartedAsync(CancellationToken.None);

        _signInMethodService.Verify(x => x.GetSignInMethodsAsync(It.IsAny<ApplicationUser>()), Times.Never());
    }

    [Fact]
    public async Task StartedAsync_DefaultsThatKeepAMethod_Pass()
    {
        var validator = CreateValidator(new() { ["Manager"] = new() { ["Password"] = false } });

        await validator.Invoking(x => x.StartedAsync(CancellationToken.None)).Should().NotThrowAsync();
    }

    [Theory]
    [InlineData("Manager")]
    [InlineData("*")]
    public async Task StartedAsync_DefaultsThatDisableEveryMethod_StopTheStart(string accountType)
    {
        var validator = CreateValidator(new() { [accountType] = new() { ["password"] = false, ["AzureAD"] = false } });

        await validator.Invoking(x => x.StartedAsync(CancellationToken.None))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage($"*{accountType} disables every sign-in method*");
    }

    [Fact]
    public async Task StartedAsync_UnknownMethodName_IsAWarning()
    {
        var validator = CreateValidator(new() { ["Manager"] = new() { ["Telepathy"] = false } });

        await validator.StartedAsync(CancellationToken.None);

        _logger.Verify(x => x.Log(LogLevel.Warning, It.IsAny<EventId>(), It.Is<It.IsAnyType>((v, _) => v.ToString()!.Contains("Telepathy")),
            It.IsAny<Exception>(), It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Once());
    }
}
