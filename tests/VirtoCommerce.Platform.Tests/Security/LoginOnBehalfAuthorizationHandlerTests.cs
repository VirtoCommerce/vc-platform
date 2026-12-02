using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Newtonsoft.Json;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.Authorization;
using Xunit;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;

namespace VirtoCommerce.Platform.Tests.Security;

public class LoginOnBehalfAuthorizationHandlerTests
{
    private const string _authenticationType = "test";
    private const string _testPermission = "test:read";
    private readonly ApplicationUser _impersonatedUser = new() { Id = "user-1" };

    [Theory]
    [InlineData(SecurityLoginOnBehalf, null, null, true)]
    [InlineData(SecurityLoginOnBehalf, null, "test-scope", false)]
    [InlineData(SecurityLoginOnBehalf, "test-scope", null, false)]
    [InlineData(SecurityLoginOnBehalf, "test-scope", "test-scope", false)]
    [InlineData(_testPermission, null, null, false)]
    public async Task HandleAsync_OperatorHasLoginOnBehalf_FailsWithoutScopes(string requiredPermission, string firstScope, string secondScope, bool expectedHasFailed)
    {
        // Arrange
        Claim[] operatorClaims =
        [
            PermissionClaim(SecurityLoginOnBehalf, firstScope),
            PermissionClaim(SecurityLoginOnBehalf, secondScope),
        ];

        var requirement = new PermissionAuthorizationRequirement(requiredPermission);
        var context = CreateContext(operatorClaims, requirement);
        var handler = CreateHandler();

        // Act
        await handler.HandleAsync(context);

        // Assert
        Assert.Equal(expectedHasFailed, context.HasFailed);
    }

    [Theory]
    [InlineData(SecurityLoginOnBehalf, false, true)]
    [InlineData(SecurityLoginOnBehalf, true, true)]
    [InlineData(_testPermission, false, false)]
    [InlineData(_testPermission, true, false)]
    public async Task HandleAsync_ImpersonatedUserIsAdministrator_Fails(string requiredPermission, bool isOperatorAdministrator, bool expectedHasFailed)
    {
        // Arrange
        _impersonatedUser.IsAdministrator = true;

        List<Claim> operatorClaims = [PermissionClaim(SecurityLoginOnBehalf, "test-scope")];

        if (isOperatorAdministrator)
        {
            operatorClaims.Add(new Claim(ClaimTypes.Role, Administrator));
        }

        var requirement = new PermissionAuthorizationRequirement(requiredPermission);
        var context = CreateContext(operatorClaims, requirement);
        var handler = CreateHandler();

        // Act
        await handler.HandleAsync(context);

        // Assert
        Assert.Equal(expectedHasFailed, context.HasFailed);
    }


    private static Claim PermissionClaim(string permission, string scope = null)
    {
        var result = new Permission { Name = permission };

        if (scope != null)
        {
            result.AssignedScopes.Add(new TestScope { Scope = scope });
        }

        return result.ToClaim(new JsonSerializerSettings());
    }

    private AuthorizationHandlerContext CreateContext(IEnumerable<Claim> operatorClaims, PermissionAuthorizationRequirement requirement)
    {
        var operatorPrincipal = new ClaimsPrincipal(new ClaimsIdentity(operatorClaims, _authenticationType));

        return new AuthorizationHandlerContext([requirement], operatorPrincipal, _impersonatedUser);
    }

    private static LoginOnBehalfAuthorizationHandler CreateHandler()
    {
        return new LoginOnBehalfAuthorizationHandler();
    }

    private sealed class TestScope : PermissionScope;
}
