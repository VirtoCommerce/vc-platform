using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Security.PlatformWebMockHelper;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class CustomUserManagerCreateTests
{
    // Role memberships are added from Roles only
    [Fact]
    public async Task CreateAsync_WithUserRoles_DoesNotSaveThem()
    {
        ApplicationUser stored = null;
        var userStoreMock = new Mock<IUserStore<ApplicationUser>>();
        userStoreMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>()))
            .Callback((ApplicationUser user, CancellationToken _) => stored = user)
            .ReturnsAsync(IdentityResult.Success);

        var userManager = SecurityMockHelper.TestCustomUserManager(userStoreMock, new EventPublisherStub());

        var result = await userManager.CreateAsync(new ApplicationUser
        {
            UserName = "new-user",
            UserRoles = [new IdentityUserRole<string> { RoleId = "escalation-target" }],
        });

        result.Succeeded.Should().BeTrue();
        stored.UserRoles.Should().BeNull();
    }
}
