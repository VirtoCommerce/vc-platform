using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Services;
using Xunit;
using static VirtoCommerce.Platform.Tests.Security.LocalTimeZoneScope;

namespace VirtoCommerce.Platform.Tests.Security;

[Collection(LocalTimeZoneCollection.Name)]
public class UserLockoutServiceTests
{
    private readonly Mock<UserManager<ApplicationUser>> _userManager = new(
        Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);

    private readonly Mock<IUserSessionsService> _sessionsService = new();

    [Fact]
    public async Task LockAsync_LocksPermanentlyAndTerminatesAllSessions()
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1" };
        DateTimeOffset? lockoutEnd = null;
        _userManager
            .Setup(x => x.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>()))
            .Callback<ApplicationUser, DateTimeOffset?>((_, end) => lockoutEnd = end)
            .ReturnsAsync(IdentityResult.Success);
        var service = CreateService();

        // Act
        var result = await service.LockAsync(user);

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal(DateTimeOffset.MaxValue, lockoutEnd);
        _sessionsService.Verify(x => x.TerminateAllUserSessionsOrThrow("user-1"), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(-5)]
    public async Task LockAsync_AnyServerTimeZone_WritesSameLockoutEnd(int utcOffsetHours)
    {
        // Arrange
        using var timeZone = SetTimeZone(TimeSpan.FromHours(utcOffsetHours));
        var user = new ApplicationUser { Id = "user-1" };
        DateTimeOffset? lockoutEnd = null;

        _userManager
            .Setup(x => x.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>()))
            .Callback<ApplicationUser, DateTimeOffset?>((_, end) => lockoutEnd = end)
            .ReturnsAsync(IdentityResult.Success);

        var expectedLockoutEnd = DateTimeOffset.MaxValue;
        var service = CreateService();

        // Act
        await service.LockAsync(user);

        // Assert
        Assert.Equal(expectedLockoutEnd, lockoutEnd);
    }

    [Fact]
    public async Task LockAsync_LockFails_DoesNotTerminateSessionsAndReturnsFailure()
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1" };
        var failure = IdentityResult.Failed(new IdentityError { Code = "UserLockoutNotEnabled" });
        _userManager
            .Setup(x => x.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>()))
            .ReturnsAsync(failure);
        var service = CreateService();

        // Act
        var result = await service.LockAsync(user);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal("UserLockoutNotEnabled", result.Errors.Single().Code);
        _sessionsService.Verify(x => x.TerminateAllUserSessionsOrThrow(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task LockAsync_SessionsCannotBeTerminated_ReturnsError()
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1" };
        _userManager
            .Setup(x => x.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>()))
            .ReturnsAsync(IdentityResult.Success);
        _sessionsService
            .Setup(x => x.TerminateAllUserSessionsOrThrow("user-1"))
            .ThrowsAsync(new InvalidOperationException());
        var service = CreateService();

        // Act
        var result = await service.LockAsync(user);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal(CommonErrorDescriber.SessionsNotTerminatedCode, result.Errors.Single().Code);
    }

    [Fact]
    public async Task UnlockAsync_ResetsFailedCountAndRemovesLockWithoutTerminatingSessions()
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1" };
        DateTimeOffset? lockoutEnd = DateTimeOffset.MaxValue;
        _userManager
            .Setup(x => x.ResetAccessFailedCountAsync(user))
            .ReturnsAsync(IdentityResult.Success);
        _userManager
            .Setup(x => x.SetLockoutEndDateAsync(user, It.IsAny<DateTimeOffset?>()))
            .Callback<ApplicationUser, DateTimeOffset?>((_, end) => lockoutEnd = end)
            .ReturnsAsync(IdentityResult.Success);
        var service = CreateService();

        // Act
        var result = await service.UnlockAsync(user);

        // Assert
        Assert.True(result.Succeeded);
        Assert.Equal(DateTimeOffset.MinValue, lockoutEnd);
        _userManager.Verify(x => x.ResetAccessFailedCountAsync(user), Times.Once);
        _sessionsService.Verify(x => x.TerminateAllUserSessionsOrThrow(It.IsAny<string>()), Times.Never);
    }

    // Why SecurityController.LockUser turns lockout on first: ASP.NET Identity itself refuses to lock an account whose lockout
    // is off, so LockAsync fails for such accounts (old accounts such as the first administrator).
    [Theory]
    [InlineData(false, false, "UserLockoutNotEnabled")]
    [InlineData(true, true, null)]
    public async Task LockAsync_RealUserManager_LocksOnlyAnAccountWithLockoutOn(bool lockoutEnabled, bool expectedSucceeded, string expectedErrorCode)
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1", LockoutEnabled = lockoutEnabled };
        var store = new Mock<IUserStore<ApplicationUser>>();
        var lockoutStore = store.As<IUserLockoutStore<ApplicationUser>>();
        lockoutStore
            .Setup(x => x.GetLockoutEnabledAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ApplicationUser u, CancellationToken _) => u.LockoutEnabled);
        lockoutStore
            .Setup(x => x.SetLockoutEndDateAsync(It.IsAny<ApplicationUser>(), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()))
            .Callback((ApplicationUser u, DateTimeOffset? end, CancellationToken _) => u.LockoutEnd = end)
            .Returns(Task.CompletedTask);
        store
            .Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityResult.Success);
        var userManager = new UserManager<ApplicationUser>(
            store.Object, null, null, null, null, null, new IdentityErrorDescriber(), null, Mock.Of<ILogger<UserManager<ApplicationUser>>>());
        var service = new UserLockoutService(userManager, _sessionsService.Object, Mock.Of<ILogger<UserLockoutService>>());

        // Act
        var result = await service.LockAsync(user);

        // Assert
        Assert.Equal(expectedSucceeded, result.Succeeded);
        Assert.Equal(expectedErrorCode, result.Errors.SingleOrDefault()?.Code);
        Assert.Equal(expectedSucceeded ? DateTimeOffset.MaxValue : null, user.LockoutEnd);
    }

    private UserLockoutService CreateService()
    {
        return new UserLockoutService(_userManager.Object, _sessionsService.Object, Mock.Of<ILogger<UserLockoutService>>());
    }
}
