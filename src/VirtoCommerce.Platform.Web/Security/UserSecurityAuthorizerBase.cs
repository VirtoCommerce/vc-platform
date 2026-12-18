using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// The rules shared by <see cref="UserSecurityChangeAuthorizer"/> and <see cref="UserAccountManagementAuthorizer"/>:
/// administrator accounts, which roles a principal may assign, and whether it has the permissions of a role at least
/// as widely itself.
/// </summary>
public abstract class UserSecurityAuthorizerBase(IOptions<MvcNewtonsoftJsonOptions> jsonOptions)
{
    private readonly MvcNewtonsoftJsonOptions _jsonOptions = jsonOptions.Value ?? new MvcNewtonsoftJsonOptions();

    /// <summary>
    /// The permissions that let a user manage users and roles. A role that has one of them may be assigned, removed or
    /// taken over only by a principal that has it at least as widely: otherwise the principal could get, through another
    /// account, more than it has.
    /// </summary>
    protected virtual IReadOnlyList<string> UserManagementPermissions { get; } =
    [
        SecurityCreate, SecurityUpdate, SecurityDelete,
        SecurityUpdateRole, SecurityUpdateAccountType, SecurityUpdateAdministrator,
        SecurityRolesCreate, SecurityRolesUpdate, SecurityRolesDelete,
        SecurityGenerateToken, SecurityRevokeToken, SecurityLoginOnBehalf,
        SecurityUpdateSignInMethods, SecurityUpdateSignInKeys, SecurityUpdatePassword, SecurityUpdateEmail,
    ];

    /// <summary>
    /// An administrator, unless the identity is limited to some permissions (see <see cref="GetLimitedPermissions"/>).
    /// </summary>
    protected virtual bool IsAdministrator(ClaimsPrincipal principal)
    {
        return principal.IsInRole(Administrator) && GetLimitedPermissions(principal) == null;
    }

    /// <summary>
    /// The permissions an identity is limited to by the limited_permissions claim (an identity a cookie grants when
    /// bearer authentication is on); null when it is not limited. A limited identity has only these permissions, as
    /// the platform's permission authorization handler grants them, whatever its roles give.
    /// </summary>
    protected virtual IList<string> GetLimitedPermissions(ClaimsPrincipal principal)
    {
        var claim = principal.FindFirst(PlatformConstants.Security.Claims.LimitedPermissionsClaimType);
        return claim?.Value.Split(PlatformConstants.Security.Claims.PermissionClaimTypeDelimiter, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Whether the principal has the permission without scopes, within its limited permissions if it has any.
    /// </summary>
    protected virtual bool HasGlobalPermission(ClaimsPrincipal principal, string permissionName)
    {
        var limitedPermissions = GetLimitedPermissions(principal);
        return limitedPermissions != null
            ? limitedPermissions.Contains(permissionName)
            : principal.HasGlobalPermission(permissionName);
    }

    /// <summary>
    /// An administrator account may be changed only with platform:security:update:administrator.
    /// </summary>
    protected virtual IList<string> GetAdministratorAccountDenialReasons(ClaimsPrincipal principal)
    {
        return HasGlobalPermission(principal, SecurityUpdateAdministrator)
            ? []
            : [$"Changing an administrator account requires the {SecurityUpdateAdministrator} permission."];
    }

    protected virtual string GetAccountType(string userType)
    {
        return string.IsNullOrEmpty(userType) ? nameof(UserType.Customer) : userType;
    }

    /// <summary>
    /// The permission as each role of the principal that has it gives it, with that role's scopes; none when the principal
    /// is limited to permissions that do not include it.
    /// </summary>
    protected virtual IList<Permission> FindPermissions(ClaimsPrincipal principal, string permissionName)
    {
        var limitedPermissions = GetLimitedPermissions(principal);
        if (limitedPermissions != null && !limitedPermissions.Contains(permissionName))
        {
            return [];
        }

        return principal.FindPermissions(permissionName, _jsonOptions.SerializerSettings);
    }

    /// <summary>
    /// Whether platform:security:update:role, as one role of the principal has it, allows assigning or removing the role
    /// for users of all these account types: <see cref="RoleScope"/> limits the roles, <see cref="AccountTypeScope"/> the
    /// account types, and the permission without scopes allows everything.
    /// </summary>
    protected virtual bool AllowsRole(Permission updateRolePermission, string roleName, IList<string> accountTypes)
    {
        var scopes = updateRolePermission.AssignedScopes ?? [];

        var roleScopes = scopes.Where(x => x.Type.EqualsIgnoreCase(nameof(RoleScope))).ToList();
        var accountTypeScopes = scopes.Where(x => x.Type.EqualsIgnoreCase(nameof(AccountTypeScope))).ToList();

        var roleAllowed = roleScopes.Count == 0 || roleScopes.Exists(x => x.Scope.EqualsIgnoreCase(roleName));
        var accountTypesAllowed = accountTypeScopes.Count == 0 || accountTypes.All(type => accountTypeScopes.Exists(x => x.Scope.EqualsIgnoreCase(type)));

        return roleAllowed && accountTypesAllowed;
    }

    /// <summary>
    /// Why the principal may not assign or remove the role for users of these account types (all of them, when the account
    /// type changes): one role of the principal that has platform:security:update:role must allow it, and the principal
    /// must have the user management permissions of the role at least as widely. The scopes of different roles of the
    /// principal are not combined. The same check decides whether the principal may manage an account with this role.
    /// </summary>
    protected virtual IList<string> GetRoleGrantDenialReasons(ClaimsPrincipal principal, Role role, IList<string> accountTypes)
    {
        var updateRolePermissions = FindPermissions(principal, SecurityUpdateRole);
        if (updateRolePermissions.Count == 0)
        {
            return [$"Assigning or removing roles requires the {SecurityUpdateRole} permission."];
        }

        if (!updateRolePermissions.Any(x => AllowsRole(x, role.Name, accountTypes)))
        {
            return [accountTypes.Count > 1
                ? $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role.Name}' for a user whose account type changes from {accountTypes[0]} to {accountTypes[1]}: the permission must allow both account types."
                : $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role.Name}' for a user of account type {accountTypes[0]}."];
        }

        var permissionsNotHeld = GetPermissionsNotHeld(principal, role);
        return permissionsNotHeld.Count > 0
            ? [$"Assigning or removing the role '{role.Name}' requires its permissions at least as widely as the role has them: {string.Join(", ", permissionsNotHeld)}."]
            : [];
    }

    /// <summary>
    /// The user management permissions the role has and the principal does not have at least as widely.
    /// </summary>
    protected virtual IList<string> GetPermissionsNotHeld(ClaimsPrincipal principal, Role role)
    {
        return (role.Permissions ?? [])
            .Where(x => x != null && UserManagementPermissions.Contains(x.Name, StringComparer.OrdinalIgnoreCase))
            .Where(rolePermission => !FindPermissions(principal, rolePermission.Name).Any(x => IsAtLeastAsWide(x, rolePermission)))
            .Select(x => x.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Whether <paramref name="permission"/> allows everything <paramref name="other"/> allows: every scope type that limits
    /// it also limits the other one, and every value the other one is limited to is among its own values.
    /// </summary>
    protected virtual bool IsAtLeastAsWide(Permission permission, Permission other)
    {
        var scopes = permission.AssignedScopes ?? [];
        var otherScopes = other.AssignedScopes ?? [];

        return scopes
            .GroupBy(x => x.Type, StringComparer.OrdinalIgnoreCase)
            .All(group =>
            {
                var otherValues = otherScopes.Where(x => x.Type.EqualsIgnoreCase(group.Key)).Select(x => x.Scope).ToList();
                return otherValues.Count > 0 && otherValues.TrueForAll(value => group.Any(x => x.Scope.EqualsIgnoreCase(value)));
            });
    }

    /// <summary>
    /// The roles with a name, without repeated names. A stored role named like a system role is checked like any other:
    /// it gives its permissions to its holders even though it does not give the system role.
    /// </summary>
    protected static IList<Role> GetDistinctRoles(IEnumerable<Role> roles)
    {
        return (roles ?? [])
            .Where(x => !string.IsNullOrEmpty(x?.Name))
            .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
