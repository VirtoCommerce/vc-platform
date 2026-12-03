using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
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

    [Theory]
    [InlineData(null, false)]
    [InlineData("test-scope", true)]
    public async Task AuthorizeAsync_ScopeHandlerSucceeds_SucceedsOnlyWithScope(string scope, bool expectedSucceeded)
    {
        // Arrange
        var operatorPrincipal = new ClaimsPrincipal(new ClaimsIdentity([PermissionClaim(SecurityLoginOnBehalf, scope)], _authenticationType));
        var authorizationService = CreateAuthorizationService(new SucceedingScopeHandler());

        // Act
        var result = await authorizationService.AuthorizeAsync(operatorPrincipal, _impersonatedUser, new LoginOnBehalfRequirement());

        // Assert
        Assert.Equal(expectedSucceeded, result.Succeeded);
    }

    [Fact]
    public async Task AuthorizeAsync_AdministratorWithoutPermission_Fails()
    {
        // Arrange
        var operatorPrincipal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, Administrator)], _authenticationType));
        var authorizationService = CreateAuthorizationService();

        // Act
        var result = await authorizationService.AuthorizeAsync(operatorPrincipal, _impersonatedUser, new LoginOnBehalfRequirement());

        // Assert
        Assert.False(result.Succeeded);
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

    private static IAuthorizationService CreateAuthorizationService(params IAuthorizationHandler[] handlers)
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddAuthorizationCore();
        services.AddSingleton<IAuthorizationHandler, DefaultPermissionAuthorizationHandler>();
        services.AddSingleton<IAuthorizationHandler, LoginOnBehalfAuthorizationHandler>();

        foreach (var handler in handlers)
        {
            services.AddSingleton(handler);
        }

        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    private sealed class TestScope : PermissionScope;

    private sealed class SucceedingScopeHandler : AuthorizationHandler<LoginOnBehalfRequirement, ApplicationUser>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, LoginOnBehalfRequirement requirement, ApplicationUser resource)
        {
            context.Succeed(requirement);

            return Task.CompletedTask;
        }
    }
}
