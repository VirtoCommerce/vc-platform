using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Web.Security;

public class UserSignInMethodsAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions)
    : UserSecurityAuthorizerBase(jsonOptions), IUserSignInMethodsAuthorizer
{
    public virtual IList<string> GetDenialReasons(ClaimsPrincipal principal, string permissionName, string accountType, bool isAdministratorAccount)
    {
        if (principal == null || IsAdministrator(principal))
        {
            return [];
        }

        if (isAdministratorAccount)
        {
            var administratorDenials = GetAdministratorAccountDenialReasons(principal);
            if (administratorDenials.Count > 0)
            {
                return administratorDenials;
            }
        }

        var permissions = FindPermissions(principal, permissionName);
        if (permissions.Count == 0)
        {
            return [$"The {permissionName} permission is required."];
        }

        var type = GetAccountType(accountType);
        return permissions.Any(x => AllowsAccountType(x, type))
            ? []
            : [$"The {permissionName} permission does not allow users of account type {type}."];
    }

    protected virtual bool AllowsAccountType(Permission permission, string accountType)
    {
        var accountTypeScopes = (permission.AssignedScopes ?? [])
            .Where(x => x.Type.EqualsIgnoreCase(nameof(AccountTypeScope)))
            .ToList();

        return accountTypeScopes.Count == 0 || accountTypeScopes.Exists(x => x.Scope.EqualsIgnoreCase(accountType));
    }
}
