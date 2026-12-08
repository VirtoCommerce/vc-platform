using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// A user's account may be managed only by a principal that could have granted all of its access itself: see
/// <see cref="IUserAccountManagementAuthorizer.GetDenialReasons"/>. Administrators are not checked.
/// </summary>
public class UserAccountManagementAuthorizer(IOptions<MvcNewtonsoftJsonOptions> jsonOptions)
    : UserSecurityAuthorizerBase(jsonOptions), IUserAccountManagementAuthorizer
{
    public virtual IList<string> GetDenialReasons(ClaimsPrincipal principal, ApplicationUser user, IList<Role> userRoles)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(user);

        if (IsAdministrator(principal))
        {
            return [];
        }

        if (user.IsAdministrator)
        {
            return GetAdministratorAccountDenialReasons(principal);
        }

        // The principal must be able to grant every role of the account for its account type
        IList<string> accountTypes = [GetAccountType(user.UserType)];
        return GetDistinctRoles(userRoles)
            .SelectMany(role => GetRoleGrantDenialReasons(principal, role, accountTypes))
            .Distinct()
            .ToList();
    }
}
