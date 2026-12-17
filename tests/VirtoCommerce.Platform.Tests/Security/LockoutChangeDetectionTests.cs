using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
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
    // Identity keeps the end date of a lockout that is over: locking such an account again must still count as a lock
    [InlineData(Lockout.Expired, Lockout.Permanent, "User locked")]
    [InlineData(Lockout.Expired, Lockout.Temporary, "User locked")]
    [InlineData(Lockout.Null, Lockout.Permanent, "User locked")]
    [InlineData(Lockout.MinValue, Lockout.Temporary, "User locked")]
    [InlineData(Lockout.Permanent, Lockout.MinValue, "User unlocked")]
    [InlineData(Lockout.Temporary, Lockout.Null, "User unlocked")]
    [InlineData(Lockout.Permanent, Lockout.Expired, "User unlocked")]
    [InlineData(Lockout.Expired, Lockout.MinValue, null)]
    [InlineData(Lockout.Temporary, Lockout.Permanent, null)]
    [InlineData(Lockout.Null, Lockout.MinValue, null)]
    public void DetectUserChanges_LockoutEndChanged_ReportsOnlyALockoutThatStartsOrEnds(Lockout oldLockout, Lockout newLockout, string expectedChange)
    {
        var oldUser = CreateUser(oldLockout);
        var newUser = CreateUser(newLockout);

        var changes = newUser.DetectUserChanges(oldUser);

        var lockoutChanges = changes.Values.Where(x => x is "User locked" or "User unlocked");
        if (expectedChange is null)
        {
            lockoutChanges.Should().BeEmpty();
        }
        else
        {
            lockoutChanges.Should().Equal(expectedChange);
        }
    }

    [Fact]
    public void DetectUserChanges_LockoutEnabledWithFutureEnd_ReportsLock()
    {
        var oldUser = CreateUser(Lockout.Permanent);
        oldUser.LockoutEnabled = false;
        var newUser = CreateUser(Lockout.Permanent);

        var changes = newUser.DetectUserChanges(oldUser);

        changes.Values.Should().Contain("User locked");
    }

    [Fact]
    public async Task Handle_ExpiredLockoutEnd_KeepsSessions()
    {
        var sessionService = new Mock<IUserSessionsService>();
        var handler = CreateRevokeHandler(sessionService);
        var oldUser = CreateUser(Lockout.Expired);
        var newUser = CreateUser(Lockout.Expired);
        newUser.Email = "changed@example.com";

        await handler.Handle(new UserChangedEvent([new GenericChangedEntry<ApplicationUser>(newUser, oldUser, EntryState.Modified)]));

        sessionService.Verify(x => x.TerminateAllUserSessions(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Handle_LockoutActive_TerminatesSessions()
    {
        var sessionService = new Mock<IUserSessionsService>();
        var handler = CreateRevokeHandler(sessionService);
        var oldUser = CreateUser(Lockout.Expired);
        var newUser = CreateUser(Lockout.Permanent);

        await handler.Handle(new UserChangedEvent([new GenericChangedEntry<ApplicationUser>(newUser, oldUser, EntryState.Modified)]));

        sessionService.Verify(x => x.TerminateAllUserSessions("user-1"), Times.Once);
    }

    private static RevokeUserTokenEventHandler CreateRevokeHandler(Mock<IUserSessionsService> sessionService)
    {
        return new RevokeUserTokenEventHandler(() => (sessionService.Object, Mock.Of<IServiceScope>()));
    }

    private static ApplicationUser CreateUser(Lockout lockout)
    {
        return new ApplicationUser
        {
            Id = "user-1",
            UserName = "user",
            Email = "user@example.com",
            LockoutEnabled = true,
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
