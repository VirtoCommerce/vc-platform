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
    private readonly ApplicationUser _impersonatedUser = new() { Id = "user-1" };

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, "test-scope", false)]
    [InlineData("test-scope", null, false)]
    [InlineData("test-scope", "test-scope", false)]
    public async Task HandleAsync_OperatorHasLoginOnBehalf_FailsWithoutScopes(string firstScope, string secondScope, bool expectedHasFailed)
    {
        // Arrange
        Claim[] operatorClaims =
        [
            PermissionClaim(SecurityLoginOnBehalf, firstScope),
            PermissionClaim(SecurityLoginOnBehalf, secondScope),
        ];

        var requirement = new PermissionAuthorizationRequirement(SecurityLoginOnBehalf);
        var context = CreateContext(operatorClaims, requirement);
        var handler = CreateHandler();

        // Act
        await handler.HandleAsync(context);

        // Assert
        Assert.Equal(expectedHasFailed, context.HasFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_ImpersonatedUserIsAdministrator_Fails(bool isOperatorAdministrator)
    {
        // Arrange
        _impersonatedUser.IsAdministrator = true;

        List<Claim> operatorClaims = [PermissionClaim(SecurityLoginOnBehalf, "test-scope")];

        if (isOperatorAdministrator)
        {
            operatorClaims.Add(new Claim(ClaimTypes.Role, Administrator));
        }

        var requirement = new LoginOnBehalfRequirement();
        var context = CreateContext(operatorClaims, requirement);
        var handler = CreateHandler();

        // Act
        await handler.HandleAsync(context);

        // Assert
        Assert.True(context.HasFailed);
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
