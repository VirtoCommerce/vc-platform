using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core;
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
    [InlineData(false, true, "Lockout enabled")]
    [InlineData(true, false, "Lockout disabled")]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void DetectUserChanges_LockoutEnabledChanged_ReportsUserUpdated(bool oldLockoutEnabled, bool newLockoutEnabled, string expectedChange)
    {
        // Arrange
        var oldUser = CreateUser(Lockout.Null, oldLockoutEnabled);
        var newUser = CreateUser(Lockout.Null, newLockoutEnabled);

        // Act
        var changes = newUser.DetectUserChanges(oldUser);

        // Assert
        var lockoutChanges = changes.Values.Where(x => x is "Lockout enabled" or "Lockout disabled").ToList();
        if (expectedChange is null)
        {
            Assert.Empty(lockoutChanges);
        }
        else
        {
            Assert.Equal([expectedChange], lockoutChanges);
            Assert.Contains(expectedChange, changes[PlatformConstants.Security.Changes.UserUpdated]);
        }
    }

    [Theory]
    [InlineData(EntryState.Modified, Lockout.Permanent)]
    [InlineData(EntryState.Modified, Lockout.Temporary)]
    [InlineData(EntryState.Modified, Lockout.Expired)]
    [InlineData(EntryState.Added, Lockout.Permanent)]
    public async Task RevokeHandle_LockedUser_DoesNotTerminateSessions(EntryState state, Lockout lockout)
    {
        // Arrange
        var newUser = CreateUser(lockout);
        var oldUser = CreateUser(Lockout.Null);
        var sessionService = new Mock<IUserSessionsService>();
        var handler = new RevokeUserTokenEventHandler(() => (sessionService.Object, Mock.Of<IServiceScope>()));
        var entry = state == EntryState.Added
            ? new GenericChangedEntry<ApplicationUser>(newUser, state)
            : new GenericChangedEntry<ApplicationUser>(newUser, oldUser, state);

        // Act
        await handler.Handle(new UserChangedEvent([entry]));

        // Assert
        sessionService.Verify(x => x.TerminateAllUserSessions(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task RevokeHandle_DeletedUser_TerminatesSessions()
    {
        // Arrange
        var user = CreateUser(Lockout.Null);
        var sessionService = new Mock<IUserSessionsService>();
        var handler = new RevokeUserTokenEventHandler(() => (sessionService.Object, Mock.Of<IServiceScope>()));

        // Act
        await handler.Handle(new UserChangedEvent([new GenericChangedEntry<ApplicationUser>(user, EntryState.Deleted)]));

        // Assert
        sessionService.Verify(x => x.TerminateAllUserSessions("user-1"), Times.Once);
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
                Lockout.Permanent => DateTimeOffset.MaxValue,
                _ => throw new ArgumentOutOfRangeException(nameof(lockout)),
            },
        };
    }
}
