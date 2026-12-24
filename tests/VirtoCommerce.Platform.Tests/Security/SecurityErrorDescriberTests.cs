using System;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.OpenIddict;
using Xunit;
using static VirtoCommerce.Platform.Tests.Security.LocalTimeZoneScope;

namespace VirtoCommerce.Platform.Tests.Security;

[Collection(LocalTimeZoneCollection.Name)]
public class SecurityErrorDescriberTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-5)]
    public void GetLockoutError_PermanentLockoutInAnyServerTimeZone_ReturnsUserIsLockedOut(int utcOffsetHours)
    {
        // Arrange
        using var timeZone = SetTimeZone(TimeSpan.FromHours(utcOffsetHours));
        var user = new ApplicationUser { LockoutEnabled = true, LockoutEnd = DateTimeOffset.MaxValue };
        var expectedErrorCode = "user_is_locked_out";

        // Act
        var error = SecurityErrorDescriber.GetLockoutError(user);

        // Assert
        Assert.Equal(expectedErrorCode, error.Code);
    }

    [Fact]
    public void GetLockoutError_TemporaryLockout_ReturnsUserIsTemporaryLockedOut()
    {
        // Arrange
        var user = new ApplicationUser { LockoutEnabled = true, LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(30) };
        var expectedErrorCode = "user_is_temporary_locked_out";

        // Act
        var error = SecurityErrorDescriber.GetLockoutError(user);

        // Assert
        Assert.Equal(expectedErrorCode, error.Code);
    }
}
