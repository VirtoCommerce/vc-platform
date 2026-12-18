using System;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.OpenIddict;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class SecurityErrorDescriberTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    [InlineData(-14)]
    public void GetLockoutError_PermanentLock_ReturnsUserIsLockedOut(int hoursBeforeMax)
    {
        // Arrange
        var user = new ApplicationUser { LockoutEnd = DateTimeOffset.MaxValue.AddHours(hoursBeforeMax) };

        // Act
        var error = SecurityErrorDescriber.GetLockoutError(user);

        // Assert
        Assert.Equal(SecurityErrorDescriber.UserIsLockedOut().Code, error.Code);
    }

    [Fact]
    public void GetLockoutError_TemporaryLock_ReturnsUserIsTemporaryLockedOut()
    {
        // Arrange
        var user = new ApplicationUser { LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(15) };

        // Act
        var error = SecurityErrorDescriber.GetLockoutError(user);

        // Assert
        Assert.Equal(SecurityErrorDescriber.UserIsTemporaryLockedOut().Code, error.Code);
    }
}
