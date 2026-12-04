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
/// <item>platform:security:roles:create/update/delete — the roles themselves.</item>
/// </list>
/// Administrators are not checked.
/// </summary>
public class UserAccessChangeAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions) : IUserAccessChangeAuthorizer
{
    private readonly MvcNewtonsoftJsonOptions _jsonOptions = jsonOptions.Value ?? new MvcNewtonsoftJsonOptions();

    public virtual IList<string> GetRefusals(ClaimsPrincipal principal, UserAccessChange change)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(change);

        var refusals = new List<string>();

        if (IsAdministrator(principal))
        {
            return refusals;
        }

        var canManageAdministrators = principal.HasGlobalPermission(SecurityUpdateAdministrator);

        if (!change.IsNew && change.StoredIsAdministrator && !canManageAdministrators)
        {
            refusals.Add($"Changing an administrator account requires the {SecurityUpdateAdministrator} permission.");
            return refusals;
        }

        var storedIsAdministrator = !change.IsNew && change.StoredIsAdministrator;
        if (change.NewIsAdministrator != storedIsAdministrator && !canManageAdministrators)
        {
            refusals.Add($"Changing the administrator flag requires the {SecurityUpdateAdministrator} permission.");
        }

        var newUserType = GetAccountType(change.NewUserType);
        var storedUserType = change.IsNew ? newUserType : GetAccountType(change.StoredUserType);
        if (!storedUserType.EqualsIgnoreCase(newUserType) && !principal.HasGlobalPermission(SecurityUpdateAccountType))
        {
            refusals.Add($"Changing the account type requires the {SecurityUpdateAccountType} permission.");
        }

        var changedRoles = (change.AddedRoles ?? [])
            .Concat(change.RemovedRoles ?? [])
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (changedRoles.Count == 0)
        {
            return refusals;
        }

        var permissions = principal.FindPermissions(SecurityUpdateRole, _jsonOptions.SerializerSettings);
        if (permissions.Count == 0)
        {
            refusals.Add($"Changing the roles of a user requires the {SecurityUpdateRole} permission.");
            return refusals;
        }

        // A role is allowed when one grant of the permission allows it for every account type involved:
        // the scopes of different grants (roles of the principal) are not combined.
        var accountTypes = new List<string> { storedUserType };
        if (!newUserType.EqualsIgnoreCase(storedUserType))
        {
            accountTypes.Add(newUserType);
        }

        refusals.AddRange(changedRoles
            .Where(role => !permissions.Any(permission => Allows(permission, role, accountTypes)))
            .Select(role => $"The {SecurityUpdateRole} permission does not allow assigning or removing the role '{role}' for a user of account type {string.Join(" / ", accountTypes)}."));

        return refusals;
    }

    public virtual bool CanManageAdministrators(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return IsAdministrator(principal) || principal.HasGlobalPermission(SecurityUpdateAdministrator);
    }

    public virtual bool CanManageRoles(ClaimsPrincipal principal, string permission)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return IsAdministrator(principal) || principal.HasGlobalPermission(permission);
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

    protected static bool IsAdministrator(ClaimsPrincipal principal)
    {
        return principal.IsInRole(Administrator);
    }

    protected static string GetAccountType(string userType)
    {
        return string.IsNullOrEmpty(userType) ? nameof(UserType.Customer) : userType;
    }
}
