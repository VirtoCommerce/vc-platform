using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// Checks changes to a user's access against the dedicated permissions:
/// <list type="bullet">
/// <item>platform:security:update:role — roles of a user, limited by <see cref="RoleScope"/> and <see cref="AccountTypeScope"/>;</item>
/// <item>platform:security:update:accounttype — account type of a user;</item>
/// <item>platform:security:update:administrator — the administrator flag and administrator accounts;</item>
/// </list>
/// Another user's account (profile, password, lock, tokens, sessions, API keys, delete) may be managed only by
/// a principal that could grant all of its roles: see <see cref="GetUserManagementDenialReasons"/>.
/// Administrators are not checked.
/// </summary>
public class UserAccessChangeAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions) : IUserAccessChangeAuthorizer
{
    private readonly MvcNewtonsoftJsonOptions _jsonOptions = jsonOptions.Value ?? new MvcNewtonsoftJsonOptions();

    public virtual IList<string> GetDenialReasons(ClaimsPrincipal principal, UserAccessChange change)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(change);

        if (IsAdministrator(principal))
        {
            return [];
        }

        // Any change to an administrator account needs the permission: nothing else is checked then
        var storedIsAdministrator = !change.IsUserCreation && change.StoredIsAdministrator;
        if (storedIsAdministrator && !principal.HasGlobalPermission(SecurityUpdateAdministrator))
        {
            return [$"Changing an administrator account requires the {SecurityUpdateAdministrator} permission."];
        }

        var accountTypes = GetAccountTypes(change);

        return GetAdministratorFlagDenialReasons(principal, change.NewIsAdministrator != storedIsAdministrator)
            .Concat(GetAccountTypeDenialReasons(principal, accountTypes))
            .Concat(GetRoleDenialReasons(principal, change, accountTypes))
            .ToList();
    }

    protected virtual IEnumerable<string> GetAdministratorFlagDenialReasons(ClaimsPrincipal principal, bool flagChanged)
    {
        if (flagChanged && !principal.HasGlobalPermission(SecurityUpdateAdministrator))
        {
            yield return $"Changing the administrator flag requires the {SecurityUpdateAdministrator} permission.";
        }
    }

    /// <summary>
    /// Denies an account type change without platform:security:update:accounttype. <paramref name="accountTypes"/> holds
    /// the stored account type and, when the change sets another one, the new one.
    /// </summary>
    protected virtual IEnumerable<string> GetAccountTypeDenialReasons(ClaimsPrincipal principal, IList<string> accountTypes)
    {
        if (accountTypes.Count > 1 && !principal.HasGlobalPermission(SecurityUpdateAccountType))
        {
            yield return $"Changing the account type requires the {SecurityUpdateAccountType} permission.";
        }
    }

    /// <summary>
    /// The stored account type of the user and, when the change sets another one, the new one.
    /// A new user has only the new one.
    /// </summary>
    protected virtual IList<string> GetAccountTypes(UserAccessChange change)
    {
        var newUserType = GetAccountType(change.NewUserType);
        var storedUserType = change.IsUserCreation ? newUserType : GetAccountType(change.StoredUserType);

        return storedUserType.EqualsIgnoreCase(newUserType) ? [storedUserType] : [storedUserType, newUserType];
    }

    /// <summary>
    /// Reasons the role changes are denied. A role is allowed when one grant of platform:security:update:role
    /// allows it for every account type involved: the scopes of different grants (roles of the principal) are not combined.
    /// </summary>
    protected virtual IEnumerable<string> GetRoleDenialReasons(ClaimsPrincipal principal, UserAccessChange change, IList<string> accountTypes)
    {
        var changedRoles = (change.AddedRoles ?? [])
            .Concat(change.RemovedRoles ?? [])
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (changedRoles.Count == 0)
        {
            return [];
        }

        var permissions = principal.FindPermissions(SecurityUpdateRole, _jsonOptions.SerializerSettings);
        if (permissions.Count == 0)
        {
            return [$"Changing the roles of a user requires the {SecurityUpdateRole} permission."];
        }

        return changedRoles
            .Where(role => !permissions.Any(permission => Allows(permission, role, accountTypes)))
            .Select(role => $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role}' for a user of account type {string.Join(" / ", accountTypes)}.")
            .ToList();
    }

    public virtual IList<string> GetUserManagementDenialReasons(ClaimsPrincipal principal, ApplicationUser user, IEnumerable<string> roleNames)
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

        var roles = (roleNames ?? [])
            .Where(x => !string.IsNullOrEmpty(x) && !IsSystemRole(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (roles.Count == 0)
        {
            return [];
        }

        var permissions = principal.FindPermissions(SecurityUpdateRole, _jsonOptions.SerializerSettings);
        if (permissions.Count == 0)
        {
            return [$"Managing a user who has roles requires the {SecurityUpdateRole} permission."];
        }

        IList<string> accountTypes = [GetAccountType(user.UserType)];

        return roles
            .Where(role => !permissions.Any(permission => Allows(permission, role, accountTypes)))
            .Select(role => $"The {SecurityUpdateRole} permission does not allow managing a user with the role '{role}' and account type {accountTypes[0]}.")
            .ToList();
    }

    public virtual bool CanManageAdministrators(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return IsAdministrator(principal) || principal.HasGlobalPermission(SecurityUpdateAdministrator);
    }

    protected virtual bool Allows(Permission permission, string role, IList<string> accountTypes)
    {
        var scopes = permission.AssignedScopes ?? [];

        var roleScopes = scopes.Where(x => x.Type.EqualsIgnoreCase(nameof(RoleScope))).ToList();
        var accountTypeScopes = scopes.Where(x => x.Type.EqualsIgnoreCase(nameof(AccountTypeScope))).ToList();

        var roleAllowed = roleScopes.Count == 0 || roleScopes.Exists(x => x.Scope.EqualsIgnoreCase(role));
        var accountTypesAllowed = accountTypeScopes.Count == 0 || accountTypes.All(type => accountTypeScopes.Exists(x => x.Scope.EqualsIgnoreCase(type)));

        return roleAllowed && accountTypesAllowed;
    }

    protected virtual bool IsAdministrator(ClaimsPrincipal principal)
    {
        return principal.IsInRole(Administrator);
    }

    protected virtual string GetAccountType(string userType)
    {
        return string.IsNullOrEmpty(userType) ? nameof(UserType.Customer) : userType;
    }
}
