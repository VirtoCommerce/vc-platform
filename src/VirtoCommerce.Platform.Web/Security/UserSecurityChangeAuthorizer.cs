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
/// <item>platform:security:update:administrator — the administrator flag, administrator accounts and the account type
/// Administrator;</item>
/// <item>the user management permissions a role gets or loses need the same permissions at least as widely.</item>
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
        if (storedIsAdministrator)
        {
            var administratorAccountDenialReasons = GetAdministratorAccountDenialReasons(principal);
            if (administratorAccountDenialReasons.Count > 0)
            {
                return administratorAccountDenialReasons;
            }
        }

        var newAccountType = GetAccountType(change.NewAccountType);
        var storedAccountType = change.IsUserCreation ? newAccountType : GetAccountType(change.StoredAccountType);

        var result = GetAdministratorFlagDenialReasons(principal, change.NewIsAdministrator != storedIsAdministrator).ToList();
        result.AddRange(GetAdministratorAccountTypeDenialReasons(principal, change.IsUserCreation ? null : storedAccountType, newAccountType));
        result.AddRange(change.IsUserCreation
            ? GetNewUserAccountTypeDenialReasons(principal, newAccountType, GetAccountType(change.DefaultAccountType))
            : GetAccountTypeDenialReasons(principal, !storedAccountType.EqualsIgnoreCase(newAccountType)));
        result.AddRange(GetRoleChangeDenialReasons(principal, change, storedAccountType, newAccountType));

        return result;
    }

    protected virtual IEnumerable<string> GetAdministratorFlagDenialReasons(ClaimsPrincipal principal, bool flagChanged)
    {
        if (flagChanged && !HasGlobalPermission(principal, SecurityUpdateAdministrator))
        {
            yield return $"Changing the administrator flag requires the {SecurityUpdateAdministrator} permission.";
        }
    }

    /// <summary>
    /// Giving or taking the account type Administrator needs platform:security:update:administrator, like the administrator
    /// flag. <paramref name="storedAccountType"/> is null for a new user.
    /// </summary>
    protected virtual IEnumerable<string> GetAdministratorAccountTypeDenialReasons(ClaimsPrincipal principal, string storedAccountType, string newAccountType)
    {
        const string administrator = nameof(UserType.Administrator);
        var changed = storedAccountType == null
            ? newAccountType.EqualsIgnoreCase(administrator)
            : !storedAccountType.EqualsIgnoreCase(newAccountType) && (storedAccountType.EqualsIgnoreCase(administrator) || newAccountType.EqualsIgnoreCase(administrator));

        if (changed && !HasGlobalPermission(principal, SecurityUpdateAdministrator))
        {
            yield return $"Giving or taking the account type {administrator} requires the {SecurityUpdateAdministrator} permission.";
        }
    }

    protected virtual IEnumerable<string> GetAccountTypeDenialReasons(ClaimsPrincipal principal, bool accountTypeChanged)
    {
        if (accountTypeChanged && !HasGlobalPermission(principal, SecurityUpdateAccountType))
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
        if (HasGlobalPermission(principal, SecurityUpdateAccountType))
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

    protected virtual IEnumerable<string> GetRoleChangeDenialReasons(ClaimsPrincipal principal, UserSecurityChange change, string storedAccountType, string newAccountType)
    {
        // The roles the user keeps change with the account type too: they must be allowed for the new one
        IEnumerable<Role> keptRoles = storedAccountType.EqualsIgnoreCase(newAccountType) ? [] : change.KeptRoles ?? [];

        return GetDistinctRoles((change.AddedRoles ?? []).Concat(change.RemovedRoles ?? []).Concat(keptRoles))
            .SelectMany(role => GetRoleDenialReasons(principal, role, storedAccountType, newAccountType))
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// A role may be assigned or removed when the principal could grant it for the stored account type and the new one:
    /// see <see cref="UserSecurityAuthorizerBase.GetRoleGrantDenialReasons"/>.
    /// </summary>
    public virtual IList<string> GetRoleDenialReasons(ClaimsPrincipal principal, Role changedRole, string storedAccountType, string newAccountType)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(changedRole);

        if (IsAdministrator(principal))
        {
            return [];
        }

        storedAccountType = GetAccountType(storedAccountType);
        newAccountType = GetAccountType(newAccountType);
        IList<string> accountTypes = storedAccountType.EqualsIgnoreCase(newAccountType) ? [storedAccountType] : [storedAccountType, newAccountType];

        return GetRoleGrantDenialReasons(principal, changedRole, accountTypes);
    }

    /// <summary>
    /// The user management permissions a role gets or loses (a permission with other scopes counts as both) must be the
    /// principal's own at least as widely: otherwise a role editor could give a role, its own included, more than it has.
    /// A role sent without permissions (null) keeps the stored ones, as the role manager saves it.
    /// </summary>
    public virtual IList<string> GetRolePermissionsChangeDenialReasons(ClaimsPrincipal principal, Role storedRole, Role newRole)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(newRole);

        if (IsAdministrator(principal) || newRole.Permissions == null)
        {
            return [];
        }

        var storedPermissions = (storedRole?.Permissions ?? []).Where(x => x != null).ToList();
        var newPermissions = (newRole.Permissions ?? []).Where(x => x != null).ToList();

        var changedPermissions = newPermissions.Where(x => !storedPermissions.Exists(stored => IsSamePermission(stored, x)))
            .Concat(storedPermissions.Where(x => !newPermissions.Exists(changed => IsSamePermission(changed, x))))
            .ToList();

        var permissionsNotHeld = GetPermissionsNotHeld(principal, new Role { Name = newRole.Name, Permissions = changedPermissions });
        return permissionsNotHeld.Count > 0
            ? [$"Adding or removing these permissions of the role '{newRole.Name}' requires them at least as widely: {string.Join(", ", permissionsNotHeld)}."]
            : [];
    }

    /// <summary>
    /// The same permission name with the same scopes, in any order and case.
    /// </summary>
    protected virtual bool IsSamePermission(Permission permission, Permission other)
    {
        if (!permission.Name.EqualsIgnoreCase(other.Name))
        {
            return false;
        }

        static string Key(PermissionScope scope) => $"{scope.Type}|{scope.Scope}".ToLowerInvariant();

        var scopes = (permission.AssignedScopes ?? []).Where(x => x != null).Select(Key).ToHashSet();
        var otherScopes = (other.AssignedScopes ?? []).Where(x => x != null).Select(Key).ToHashSet();

        return scopes.SetEquals(otherScopes);
    }
}
