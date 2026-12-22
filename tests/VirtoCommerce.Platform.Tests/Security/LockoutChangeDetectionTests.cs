using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core.ChangeLog;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Security.Handlers;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class LockoutChangeDetectionTests
{
    public enum Lockout
    {
        Null,
        MinValue,
        Expired,
        Temporary,
        Permanent,
    }

    [Theory]
    [InlineData(Lockout.Null, Lockout.MinValue, null)]
    [InlineData(Lockout.Null, Lockout.Permanent, "User locked")]
    [InlineData(Lockout.MinValue, Lockout.Temporary, "User locked")]
    [InlineData(Lockout.Expired, Lockout.MinValue, null)]
    [InlineData(Lockout.Expired, Lockout.Temporary, "User locked")]
    [InlineData(Lockout.Expired, Lockout.Permanent, "User locked")]
    [InlineData(Lockout.Temporary, Lockout.Permanent, null)]
    [InlineData(Lockout.Temporary, Lockout.Null, "User unlocked")]
    [InlineData(Lockout.Permanent, Lockout.MinValue, "User unlocked")]
    [InlineData(Lockout.Permanent, Lockout.Expired, "User unlocked")]
    public void DetectUserChanges_LockoutEndChanged_ReportsOnlyALockoutThatStartsOrEnds(Lockout oldLockout, Lockout newLockout, string expectedChange)
    {
        // Arrange
        var oldUser = CreateUser(oldLockout);
        var newUser = CreateUser(newLockout);

        // Act
        var changes = newUser.DetectUserChanges(oldUser);

        // Assert
        AssertLockoutChanges(changes, expectedChange);
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(false, true, "User locked")]
    [InlineData(true, false, "User unlocked")]
    [InlineData(true, true, null)]
    public void DetectUserChanges_LockoutEnabledChangedWithFutureEnd_ReportsLockOrUnlock(bool oldLockoutEnabled, bool newLockoutEnabled, string expectedChange)
    {
        // Arrange
        var oldUser = CreateUser(Lockout.Permanent, oldLockoutEnabled);
        var newUser = CreateUser(Lockout.Permanent, newLockoutEnabled);

        // Act
        var changes = newUser.DetectUserChanges(oldUser);

        // Assert
        AssertLockoutChanges(changes, expectedChange);
    }

    [Theory]
    // Identity keeps the end date of a lockout that is over: a change of such an account must keep its sessions
    [InlineData(Lockout.Expired, true, 0)]
    [InlineData(Lockout.Null, true, 0)]
    [InlineData(Lockout.Temporary, true, 1)]
    [InlineData(Lockout.Permanent, true, 1)]
    // Identity does not lock an account that has lockout disabled
    [InlineData(Lockout.Permanent, false, 0)]
    public async Task RevokeHandle_ModifiedUser_TerminatesSessionsOnlyWhileLockoutIsActive(Lockout newLockout, bool lockoutEnabled, int expectedTerminations)
    {
        // Arrange
        var oldUser = CreateUser(Lockout.Expired);
        var newUser = CreateUser(newLockout, lockoutEnabled);
        var sessionService = new Mock<IUserSessionsService>();
        var handler = new RevokeUserTokenEventHandler(() => (sessionService.Object, Mock.Of<IServiceScope>()));

        // Act
        await handler.Handle(new UserChangedEvent([new GenericChangedEntry<ApplicationUser>(newUser, oldUser, EntryState.Modified)]));

        // Assert
        sessionService.Verify(x => x.TerminateAllUserSessions("user-1"), Times.Exactly(expectedTerminations));
    }

    [Theory]
    [InlineData(Lockout.Null, false)]
    [InlineData(Lockout.Expired, false)]
    [InlineData(Lockout.Permanent, true)]
    public async Task LogChangesHandle_AddedUser_LogsLockOnlyWhileLockoutIsActive(Lockout lockout, bool expectedLockLogged)
    {
        // Arrange
        var newUser = CreateUser(lockout);
        var details = new List<string>();
        var changeLogService = new Mock<IChangeLogService>();
        changeLogService
            .Setup(x => x.SaveChangesAsync(It.IsAny<OperationLog[]>()))
            .Callback<OperationLog[]>(operations => details.AddRange(operations.Select(x => x.Detail)))
            .Returns(Task.CompletedTask);
        var handler = new LogChangesUserChangedEventHandler(changeLogService.Object);

        // Act
        await handler.Handle(new UserChangedEvent([new GenericChangedEntry<ApplicationUser>(newUser, EntryState.Added)]));

        // Assert
        Assert.Contains("Created", details);
        Assert.Equal(expectedLockLogged, details.Contains("User locked"));
    }

    private static void AssertLockoutChanges(ListDictionary<string, string> changes, string expectedChange)
    {
        var lockoutChanges = changes.Values.Where(x => x is "User locked" or "User unlocked").ToList();

        if (expectedChange is null)
        {
            Assert.Empty(lockoutChanges);
        }
        else
        {
            Assert.Equal([expectedChange], lockoutChanges);
        }
    }

    private static ApplicationUser CreateUser(Lockout lockout, bool lockoutEnabled = true)
    {
        return new ApplicationUser
        {
            Id = "user-1",
            UserName = "user",
            Email = "user@example.com",
            LockoutEnabled = lockoutEnabled,
            LockoutEnd = lockout switch
            {
                Lockout.Null => null,
                Lockout.MinValue => DateTimeOffset.MinValue,
                Lockout.Expired => DateTimeOffset.UtcNow.AddDays(-1),
                Lockout.Temporary => DateTimeOffset.UtcNow.AddMinutes(30),
                Lockout.Permanent => DateTime.MaxValue.ToUniversalTime(),
                _ => throw new ArgumentOutOfRangeException(nameof(lockout)),
            },
        };
    }
}
