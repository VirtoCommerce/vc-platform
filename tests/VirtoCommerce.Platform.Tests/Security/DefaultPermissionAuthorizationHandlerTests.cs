using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Security.Authorization;
using Xunit;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Claims;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;

namespace VirtoCommerce.Platform.Tests.Security;

public class DefaultPermissionAuthorizationHandlerTests
{
    private const string _authenticationType = "test";
    private const string _testPermission = "test:permission";

    [Theory]
    [InlineData(_testPermission, true, true)]
    [InlineData(_testPermission, false, true)]
    [InlineData(SecurityLoginOnBehalf, true, false)]
    [InlineData(SecurityLoginOnBehalf, false, false)]
    public async Task HandleAsync_GlobalPermission_SucceedsExceptLoginOnBehalf(string permission, bool isAdministrator, bool expectedHasSucceeded)
    {
        // Arrange
        var userClaim = isAdministrator
            ? new Claim(ClaimTypes.Role, Administrator)
            : new Claim(PermissionClaimType, permission);

        var user = new ClaimsPrincipal(new ClaimsIdentity([userClaim], _authenticationType));
        var requirement = new PermissionAuthorizationRequirement(permission);
        var context = new AuthorizationHandlerContext([requirement], user, resource: null);
        var handler = new DefaultPermissionAuthorizationHandler();

        // Act
        await handler.HandleAsync(context);

        // Assert
        Assert.Equal(expectedHasSucceeded, context.HasSucceeded);
    }
}
