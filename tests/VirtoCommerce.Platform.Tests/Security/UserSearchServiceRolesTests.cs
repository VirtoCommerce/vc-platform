using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using MockQueryable;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.Services;
using VirtoCommerce.Testing;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

/// <summary>
/// Users are found by role in any case: Identity stores role names normalized, so "operator" finds the users of
/// "Operator".
/// </summary>
public class UserSearchServiceRolesTests
{
    [Theory]
    [InlineData("Operator")]
    [InlineData("operator")]
    [InlineData("OPERATOR")]
    public async Task SearchUsersAsync_RoleName_InAnyCase_FindsItsUsers(string roleName)
    {
        var operatorRole = new Role { Id = "role-1", Name = "Operator", NormalizedName = "OPERATOR" };
        var otherRole = new Role { Id = "role-2", Name = "Store admin", NormalizedName = "STORE ADMIN" };
        var users = new List<ApplicationUser>
        {
            new() { Id = "user-1", UserName = "anna", UserRoles = [new IdentityUserRole<string> { UserId = "user-1", RoleId = "role-1" }] },
            new() { Id = "user-2", UserName = "tom", UserRoles = [new IdentityUserRole<string> { UserId = "user-2", RoleId = "role-2" }] },
        };

        var service = CreateService(users, [operatorRole, otherRole]);

        var result = await service.SearchUsersAsync(new UserSearchCriteria { Roles = [roleName], Take = 10 });

        result.Results.Should().ContainSingle().Which.UserName.Should().Be("anna");
    }

    private static UserSearchService CreateService(List<ApplicationUser> users, List<Role> roles)
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        userManager.SetupGet(x => x.SupportsQueryableUsers).Returns(true);
        userManager.SetupGet(x => x.Users).Returns(users.BuildMock());

        var roleManager = new Mock<RoleManager<Role>>(Mock.Of<IRoleStore<Role>>(), null, new UpperInvariantLookupNormalizer(), null, null);
        roleManager.SetupGet(x => x.SupportsQueryableRoles).Returns(true);
        roleManager.SetupGet(x => x.Roles).Returns(roles.BuildMock());
        roleManager.Setup(x => x.NormalizeKey(It.IsAny<string>())).Returns((string key) => key?.ToUpperInvariant());

        return new UserSearchService(ScopedFactoryStub.Of(userManager.Object), ScopedFactoryStub.Of(roleManager.Object));
    }
}
