using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Security.PlatformWebMockHelper;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class CustomUserManagerRolesTests
{
    [Fact]
    public async Task UpdateAsync_RoleNameInAnotherCase_KeepsTheRole()
    {
        // "operator" for a stored "Operator" is no change: before, "Operator" was removed and "operator" not added
        var user = new ApplicationUser { Id = "user-id", UserName = "user", Roles = [new Role { Name = "operator" }] };
        var storedUser = new ApplicationUser { Id = "user-id", UserName = "user" };

        var storeMock = new Mock<IUserStore<ApplicationUser>>();
        storeMock.Setup(x => x.FindByIdAsync(user.Id, CancellationToken.None)).ReturnsAsync(storedUser);
        var userManager = SecurityMockHelper.TestCustomUserManager(storeMock, new EventPublisherStub());

        var roleStore = storeMock.As<IUserRoleStore<ApplicationUser>>();
        roleStore.Setup(x => x.GetRolesAsync(It.IsAny<ApplicationUser>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Operator"]);

        var result = await userManager.UpdateAsync(user);

        result.Succeeded.Should().BeTrue();
        roleStore.Verify(x => x.RemoveFromRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never());
        roleStore.Verify(x => x.AddToRoleAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
