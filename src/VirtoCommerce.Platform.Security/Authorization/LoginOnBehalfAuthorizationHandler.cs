using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Claims;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Security.Authorization;

public class LoginOnBehalfAuthorizationHandler : AuthorizationHandler<PermissionAuthorizationRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionAuthorizationRequirement requirement)
    {
        // Fail overrides any handler that succeeds, so these rules are always enforced.
        if (requirement.Permission == SecurityLoginOnBehalf &&
            (
                context.Resource is ApplicationUser { IsAdministrator: true } ||
                HasOnlyUnscopedPermission(context.User, SecurityLoginOnBehalf))
            )
        {
            context.Fail();
        }

        return Task.CompletedTask;
    }

    private static bool HasOnlyUnscopedPermission(ClaimsPrincipal principal, string permission)
    {
        var hasUnscopedPermission = false;

        foreach (var claim in principal.FindAll(PermissionClaimType))
        {
            var isScoped = Permission.IsScoped(claim.Value, out var name);

            if (!name.SequenceEqual(permission))
            {
                continue;
            }

            if (isScoped)
            {
                return false;
            }

            hasUnscopedPermission = true;
        }

        return hasUnscopedPermission;
    }
}
