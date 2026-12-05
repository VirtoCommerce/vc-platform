using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Security
{
    /// <summary>
    /// Custom UserCalimsPrincipalFactory responds to add claims with system roles based on user properties that can be used for authorization checks
    /// </summary>
    public class CustomUserClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, Role>
    {
        public CustomUserClaimsPrincipalFactory(UserManager<ApplicationUser> userManager, RoleManager<Role> roleManager, IOptions<IdentityOptions> options)
            : base(userManager, roleManager, options)
        {

        }
        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
        {
            var result = await base.GenerateClaimsAsync(user);

            // A stored role named like a system role must not grant it: the system roles come from the user's properties only
            foreach (var claim in result.FindAll(Options.ClaimsIdentity.RoleClaimType).Where(x => IsSystemRole(x.Value)).ToList())
            {
                result.RemoveClaim(claim);
            }

            var userType = EnumUtility.SafeParse(user.UserType, UserType.Customer);
            //need to transform isAdministrator flag and user types into special system roles claims
            if (user.IsAdministrator)
            {
                result.SetClaim(Options.ClaimsIdentity.RoleClaimType, PlatformConstants.Security.SystemRoles.Administrator);
            }
            else if (userType == UserType.Customer)
            {
                result.SetClaim(Options.ClaimsIdentity.RoleClaimType, PlatformConstants.Security.SystemRoles.Customer);
            }
            else if (userType == UserType.Manager)
            {
                result.SetClaim(Options.ClaimsIdentity.RoleClaimType, PlatformConstants.Security.SystemRoles.Manager);
            }

            result.SetClaim(PlatformConstants.Security.Claims.MemberIdClaimType, user.MemberId ?? string.Empty);
            return result;
        }

        protected static bool IsSystemRole(string roleName)
        {
            return roleName.EqualsIgnoreCase(PlatformConstants.Security.SystemRoles.Administrator)
                || roleName.EqualsIgnoreCase(PlatformConstants.Security.SystemRoles.Manager)
                || roleName.EqualsIgnoreCase(PlatformConstants.Security.SystemRoles.Customer);
        }
    }
}
