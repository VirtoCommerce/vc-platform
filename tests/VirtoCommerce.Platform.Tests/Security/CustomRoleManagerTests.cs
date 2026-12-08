using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class CustomRoleManagerTests
{
    [Fact]
    public async Task CreateAsync_KeepsThePermissionScopes()
    {
        // Arrange
        var store = new Mock<IRoleStore<Role>>();
        var claimStore = store.As<IRoleClaimStore<Role>>();
        var addedClaims = new List<Claim>();

        store.Setup(x => x.CreateAsync(It.IsAny<Role>(), It.IsAny<CancellationToken>())).ReturnsAsync(IdentityResult.Success);
        store.Setup(x => x.UpdateAsync(It.IsAny<Role>(), It.IsAny<CancellationToken>())).ReturnsAsync(IdentityResult.Success);
        store.Setup(x => x.FindByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((string name, CancellationToken _) => new Role { Id = "role-id", Name = name });
        store.Setup(x => x.FindByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((string id, CancellationToken _) => new Role { Id = id, Name = "Support" });
        claimStore
            .Setup(x => x.AddClaimAsync(It.IsAny<Role>(), It.IsAny<Claim>(), It.IsAny<CancellationToken>()))
            .Callback((Role _, Claim claim, CancellationToken _) => addedClaims.Add(claim))
            .Returns(Task.CompletedTask);

        var roleManager = new CustomRoleManager(
            Mock.Of<IPermissionsRegistrar>(),
            Mock.Of<IPlatformMemoryCache>(),
            store.Object,
            [],
            null,
            new IdentityErrorDescriber(),
            Mock.Of<ILogger<RoleManager<Role>>>(),
            Mock.Of<IHttpContextAccessor>(),
            Options.Create(new MvcNewtonsoftJsonOptions()));

        var role = new Role
        {
            Name = "Support",
            Permissions =
            [
                new Permission { Name = PlatformConstants.Security.Permissions.SecurityUpdate },
                new Permission
                {
                    Name = PlatformConstants.Security.Permissions.SecurityUpdateRole,
                    AssignedScopes = [new RoleScope { Scope = "Operator", Label = "Operator" }, new AccountTypeScope { Scope = "Customer", Label = "Customer" }],
                },
            ],
        };

        // Act
        var result = await roleManager.CreateAsync(role);

        // Assert
        result.Succeeded.Should().BeTrue();
        addedClaims.Should().HaveCount(2);
        addedClaims.Should().Contain(x => x.Value == PlatformConstants.Security.Permissions.SecurityUpdate);

        var scoped = addedClaims.Find(x => x.Value.StartsWith(PlatformConstants.Security.Permissions.SecurityUpdateRole + "|"));
        scoped.Should().NotBeNull("the scopes are stored with the permission, as UpdateAsync stores them");

        var permission = Permission.TryCreateFromClaim(scoped, new MvcNewtonsoftJsonOptions().SerializerSettings);
        permission.Name.Should().Be(PlatformConstants.Security.Permissions.SecurityUpdateRole);
        permission.AssignedScopes.Should().HaveCount(2);
        permission.AssignedScopes.Should().Contain(x => x.Type == nameof(RoleScope) && x.Scope == "Operator");
        permission.AssignedScopes.Should().Contain(x => x.Type == nameof(AccountTypeScope) && x.Scope == "Customer");
    }

    // QA: a permission sent back in another case was removed from the role: it was added, the stored claim was removed,
    // and the database removed both because it compares claims ignoring case
    [Fact]
    public async Task UpdateAsync_PermissionNameInAnotherCase_IsNoChange()
    {
        // Arrange
        var store = new Mock<IRoleStore<Role>>();
        var claimStore = store.As<IRoleClaimStore<Role>>();
        var stored = new Role { Id = "role-id", Name = "Support" };
        var jsonSettings = new MvcNewtonsoftJsonOptions().SerializerSettings;
        var storedPermission = new Permission
        {
            Name = PlatformConstants.Security.Permissions.SecurityUpdateRole,
            AssignedScopes = [new RoleScope { Scope = "Operator", Label = "Operator" }],
        };

        store.Setup(x => x.UpdateAsync(It.IsAny<Role>(), It.IsAny<CancellationToken>())).ReturnsAsync(IdentityResult.Success);
        store.Setup(x => x.FindByIdAsync("role-id", It.IsAny<CancellationToken>())).ReturnsAsync(stored);
        claimStore
            .Setup(x => x.GetClaimsAsync(It.IsAny<Role>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([storedPermission.ToClaim(jsonSettings)]);

        var roleManager = new CustomRoleManager(
            Mock.Of<IPermissionsRegistrar>(),
            Mock.Of<IPlatformMemoryCache>(),
            store.Object,
            [],
            null,
            new IdentityErrorDescriber(),
            Mock.Of<ILogger<RoleManager<Role>>>(),
            Mock.Of<IHttpContextAccessor>(),
            Options.Create(new MvcNewtonsoftJsonOptions()));

        var role = new Role
        {
            Id = "role-id",
            Name = "Support",
            Permissions =
            [
                new Permission
                {
                    Name = PlatformConstants.Security.Permissions.SecurityUpdateRole.ToUpperInvariant(),
                    AssignedScopes = [new RoleScope { Scope = "Operator", Label = "Operator" }],
                },
            ],
        };

        // Act
        var result = await roleManager.UpdateAsync(role);

        // Assert
        result.Succeeded.Should().BeTrue();
        claimStore.Verify(x => x.AddClaimAsync(It.IsAny<Role>(), It.IsAny<Claim>(), It.IsAny<CancellationToken>()), Times.Never());
        claimStore.Verify(x => x.RemoveClaimAsync(It.IsAny<Role>(), It.IsAny<Claim>(), It.IsAny<CancellationToken>()), Times.Never());
    }
}
