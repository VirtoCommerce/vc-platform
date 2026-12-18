using FluentAssertions;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class PasswordOptionsExtendedValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://admin.example.com")]
    [InlineData("http://localhost:10645/platform/")]
    public void Validate_EmptyOrAbsoluteHttpUrl_Succeeds(string baseUrl)
    {
        var result = new PasswordOptionsExtendedValidator().Validate(null, new PasswordOptionsExtended { ResetPasswordBaseUrl = baseUrl });

        result.Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("/platform")]
    [InlineData("admin.example.com")]
    [InlineData("ftp://admin.example.com")]
    [InlineData("https://admin.example.com/?q=1")]
    [InlineData("https://admin.example.com/#!/x")]
    public void Validate_RelativeOrNonHttpUrl_Fails(string baseUrl)
    {
        var result = new PasswordOptionsExtendedValidator().Validate(null, new PasswordOptionsExtended { ResetPasswordBaseUrl = baseUrl });

        result.Failed.Should().BeTrue();
    }
}
