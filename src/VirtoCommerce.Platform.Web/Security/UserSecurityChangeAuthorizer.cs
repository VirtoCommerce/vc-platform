using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// Checks changes to a user's roles, account type and administrator flag against the dedicated permissions:
/// <list type="bullet">
/// <item>platform:security:update:role — roles of a user, limited by <see cref="RoleScope"/> and <see cref="AccountTypeScope"/>;
/// a role that has user management permissions also needs them at least as widely;</item>
/// <item>platform:security:update:accounttype — the account type of a user, and any account type of a new user;</item>
/// <item>platform:security:update:administrator — the administrator flag and administrator accounts.</item>
/// </list>
/// Administrators are not checked.
/// </summary>
public class UserSecurityChangeAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions)
    : UserSecurityAuthorizerBase(jsonOptions), IUserSecurityChangeAuthorizer
{
    public virtual IList<string> GetDenialReasons(ClaimsPrincipal principal, UserSecurityChange change)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(change);

        if (IsAdministrator(principal))
        {
            return [];
        }

        var storedIsAdministrator = !change.IsUserCreation && change.StoredIsAdministrator;
        if (storedIsAdministrator && !principal.HasGlobalPermission(SecurityUpdateAdministrator))
        {
            return [$"Changing an administrator account requires the {SecurityUpdateAdministrator} permission."];
        }

        var newAccountType = GetAccountType(change.NewAccountType);
        var storedAccountType = change.IsUserCreation ? newAccountType : GetAccountType(change.StoredAccountType);

        var accountTypeDenialReasons = change.IsUserCreation
            ? GetNewUserAccountTypeDenialReasons(principal, newAccountType, GetAccountType(change.DefaultAccountType))
            : GetAccountTypeDenialReasons(principal, !storedAccountType.EqualsIgnoreCase(newAccountType));

        return GetAdministratorFlagDenialReasons(principal, change.NewIsAdministrator != storedIsAdministrator)
            .Concat(accountTypeDenialReasons)
            .Concat(GetRoleDenialReasons(principal, change, storedAccountType, newAccountType))
            .ToList();
    }

    protected virtual IEnumerable<string> GetAdministratorFlagDenialReasons(ClaimsPrincipal principal, bool flagChanged)
    {
        if (flagChanged && !principal.HasGlobalPermission(SecurityUpdateAdministrator))
        {
            yield return $"Changing the administrator flag requires the {SecurityUpdateAdministrator} permission.";
        }
    }

    protected virtual IEnumerable<string> GetAccountTypeDenialReasons(ClaimsPrincipal principal, bool accountTypeChanged)
    {
        if (accountTypeChanged && !principal.HasGlobalPermission(SecurityUpdateAccountType))
        {
            yield return $"Changing the account type requires the {SecurityUpdateAccountType} permission.";
        }
    }

    /// <summary>
    /// A new user may get any account type with platform:security:update:accounttype; otherwise one that
    /// platform:security:update:role allows (without <see cref="AccountTypeScope"/> it allows any); without either
    /// permission, only the default account type.
    /// </summary>
    protected virtual IEnumerable<string> GetNewUserAccountTypeDenialReasons(ClaimsPrincipal principal, string accountType, string defaultAccountType)
    {
        if (principal.HasGlobalPermission(SecurityUpdateAccountType))
        {
            yield break;
        }

        var updateRolePermissions = FindPermissions(principal, SecurityUpdateRole);
        if (updateRolePermissions.Count > 0)
        {
            if (!updateRolePermissions.Any(x => AllowsAccountType(x, accountType)))
            {
                yield return $"Creating a user of account type {accountType} requires the {SecurityUpdateAccountType} permission or a {SecurityUpdateRole} permission for this account type.";
            }
        }
        else if (!accountType.EqualsIgnoreCase(defaultAccountType))
        {
            yield return $"Creating a user of account type {accountType} requires the {SecurityUpdateAccountType} or {SecurityUpdateRole} permission: without them, only the default account type {defaultAccountType} is allowed.";
        }
    }

    protected virtual bool AllowsAccountType(Permission updateRolePermission, string accountType)
    {
        var accountTypeScopes = (updateRolePermission.AssignedScopes ?? []).Where(x => x.Type.EqualsIgnoreCase(nameof(AccountTypeScope))).ToList();
        return accountTypeScopes.Count == 0 || accountTypeScopes.Exists(x => x.Scope.EqualsIgnoreCase(accountType));
    }

    /// <summary>
    /// A role may be assigned or removed when one role of the principal that has platform:security:update:role allows it
    /// for the stored account type and the new one, and the principal has the user management permissions of the role at
    /// least as widely. The scopes of different roles of the principal are not combined.
    /// </summary>
    protected virtual IEnumerable<string> GetRoleDenialReasons(ClaimsPrincipal principal, UserSecurityChange change, string storedAccountType, string newAccountType)
    {
        var changedRoles = GetNonSystemRoles((change.AddedRoles ?? []).Concat(change.RemovedRoles ?? []));
        if (changedRoles.Count == 0)
        {
            return [];
        }

        var updateRolePermissions = FindPermissions(principal, SecurityUpdateRole);
        if (updateRolePermissions.Count == 0)
        {
            return [$"Changing the roles of a user requires the {SecurityUpdateRole} permission."];
        }

        var accountTypeChanged = !storedAccountType.EqualsIgnoreCase(newAccountType);
        IList<string> accountTypes = accountTypeChanged ? [storedAccountType, newAccountType] : [storedAccountType];

        var result = new List<string>();
        foreach (var role in changedRoles)
        {
            if (!updateRolePermissions.Any(x => AllowsRole(x, role.Name, accountTypes)))
            {
                result.Add(accountTypeChanged
                    ? $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role.Name}' for a user whose account type changes from {storedAccountType} to {newAccountType}: the permission must allow both account types."
                    : $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role.Name}' for a user of account type {storedAccountType}.");
                continue;
            }

            var permissionsNotHeld = GetPermissionsNotHeld(principal, role);
            if (permissionsNotHeld.Count > 0)
            {
                result.Add($"Assigning or removing the role '{role.Name}' requires its permissions at least as widely as the role has them: {string.Join(", ", permissionsNotHeld)}.");
            }
        }

        return result;
    }
}
