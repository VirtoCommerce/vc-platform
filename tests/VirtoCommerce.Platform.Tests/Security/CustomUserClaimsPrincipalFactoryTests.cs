using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security;
using Xunit;
using SystemRoles = VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;

namespace VirtoCommerce.Platform.Tests.Security;

public class CustomUserClaimsPrincipalFactoryTests
{
    private static async Task<ClaimsPrincipal> CreatePrincipalAsync(ApplicationUser user, params string[] storedRoles)
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.Setup(x => x.GetUserIdAsync(user)).ReturnsAsync(user.Id);
        userManager.Setup(x => x.GetUserNameAsync(user)).ReturnsAsync(user.UserName);
        userManager.SetupGet(x => x.SupportsUserRole).Returns(true);
        userManager.Setup(x => x.GetRolesAsync(user)).ReturnsAsync(new List<string>(storedRoles));

        var roleManager = new Mock<RoleManager<Role>>(Mock.Of<IRoleStore<Role>>(), null, null, null, null);
        roleManager.SetupGet(x => x.SupportsRoleClaims).Returns(false);

        var factory = new CustomUserClaimsPrincipalFactory(userManager.Object, roleManager.Object, Options.Create(new IdentityOptions()));

        return await factory.CreateAsync(user);
    }

    [Theory]
    [InlineData("Administrator")]
    [InlineData("Manager")]
    [InlineData("Customer")]
    public async Task StoredRoleNamedLikeTheAdministratorRole_DoesNotMakeAnAdministrator(string userType)
    {
        var user = new ApplicationUser { Id = "id", UserName = "user", UserType = userType, IsAdministrator = false };

        var principal = await CreatePrincipalAsync(user, SystemRoles.Administrator, "Operator");

        principal.IsInRole(SystemRoles.Administrator).Should().BeFalse();
    }

    [Fact]
    public async Task AdministratorAccountType_KeepsOtherStoredRoles()
    {
        // UserType "Administrator" without the flag sets no system role, so the stored role claims stay
        var user = new ApplicationUser { Id = "id", UserName = "user", UserType = "Administrator", IsAdministrator = false };

        var principal = await CreatePrincipalAsync(user, SystemRoles.Administrator, "Operator");

        principal.IsInRole("Operator").Should().BeTrue();
        principal.IsInRole(SystemRoles.Administrator).Should().BeFalse();
    }

    [Fact]
    public async Task AdministratorFlag_GivesTheAdministratorRole()
    {
        var user = new ApplicationUser { Id = "id", UserName = "admin", UserType = "Manager", IsAdministrator = true };

        var principal = await CreatePrincipalAsync(user);

        principal.IsInRole(SystemRoles.Administrator).Should().BeTrue();
    }

    [Theory]
    [InlineData("Manager", SystemRoles.Manager)]
    [InlineData("Customer", SystemRoles.Customer)]
    public async Task AccountType_GivesItsSystemRole_AndNoStoredSystemRoleSurvives(string userType, string expectedRole)
    {
        var user = new ApplicationUser { Id = "id", UserName = "user", UserType = userType };

        var principal = await CreatePrincipalAsync(user, SystemRoles.Manager.ToUpperInvariant(), SystemRoles.Customer);

        principal.IsInRole(expectedRole).Should().BeTrue();
        principal.FindAll(new IdentityOptions().ClaimsIdentity.RoleClaimType).Should().ContainSingle();
    }
}
