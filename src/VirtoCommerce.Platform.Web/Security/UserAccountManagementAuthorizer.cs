using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// Another user's account may be managed only by a principal that could have granted all of its access itself: see
/// <see cref="IUserAccountManagementAuthorizer.GetDenialReasons"/>. Administrators are not checked.
/// </summary>
public class UserAccountManagementAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions)
    : UserSecurityAuthorizerBase(jsonOptions), IUserAccountManagementAuthorizer
{
    public virtual IList<string> GetDenialReasons(ClaimsPrincipal principal, ApplicationUser user, IList<Role> roles)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(user);

        if (IsAdministrator(principal))
        {
            return [];
        }

        if (user.IsAdministrator)
        {
            return principal.HasGlobalPermission(SecurityUpdateAdministrator)
                ? []
                : [$"Changing an administrator account requires the {SecurityUpdateAdministrator} permission."];
        }

        var userRoles = GetNonSystemRoles(roles);
        if (userRoles.Count == 0)
        {
            return [];
        }

        var updateRolePermissions = FindPermissions(principal, SecurityUpdateRole);
        if (updateRolePermissions.Count == 0)
        {
            return [$"Managing a user who has roles requires the {SecurityUpdateRole} permission."];
        }

        var accountType = GetAccountType(user.UserType);
        var result = new List<string>();
        foreach (var role in userRoles)
        {
            if (!updateRolePermissions.Any(x => AllowsRole(x, role.Name, [accountType])))
            {
                result.Add($"The {SecurityUpdateRole} permission does not allow managing a user with the role '{role.Name}' and account type {accountType}.");
                continue;
            }

            var permissionsNotHeld = GetPermissionsNotHeld(principal, role);
            if (permissionsNotHeld.Count > 0)
            {
                result.Add($"Managing a user with the role '{role.Name}' requires its permissions at least as widely as the role has them: {string.Join(", ", permissionsNotHeld)}.");
            }
        }

        return result;
    }

    public virtual bool CanManageAdministrators(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return IsAdministrator(principal) || principal.HasGlobalPermission(SecurityUpdateAdministrator);
    }
}
