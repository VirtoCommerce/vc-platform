using System.Linq;
using System.Security.Claims;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Web.Tests.Security
{
    /// <summary>
    /// Principals, permissions and roles for the tests of the user security authorizers.
    /// </summary>
    internal static class UserSecurityTestData
    {
        public static ClaimsPrincipal Principal(params string[] permissionClaims)
        {
            var claims = permissionClaims.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x)).ToList();
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "name", "role"));
        }

        /// <summary>
        /// A principal whose roles give these permission claims, limited by a limited_permissions claim to only some.
        /// </summary>
        public static ClaimsPrincipal LimitedPrincipal(string[] limitedTo, params string[] permissionClaims)
        {
            var claims = permissionClaims.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x)).ToList();
            claims.Add(new Claim(PlatformConstants.Security.Claims.LimitedPermissionsClaimType, string.Join(PlatformConstants.Security.Claims.PermissionClaimTypeDelimiter, limitedTo)));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "name", "role"));
        }

        public static ClaimsPrincipal Administrator()
        {
            return new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("role", PlatformConstants.Security.SystemRoles.Administrator)], "test", "name", "role"));
        }

        /// <summary>
        /// A permission claim with scopes: name|[{"Type":...,"Scope":...}].
        /// </summary>
        public static string Scoped(string permission, params (string Type, string Scope)[] scopes)
        {
            var json = string.Join(",", scopes.Select(x => $"{{\"Type\":\"{x.Type}\",\"Scope\":\"{x.Scope}\"}}"));
            return $"{permission}|[{json}]";
        }

        public static Permission Permission(string name, params (string Type, string Scope)[] scopes)
        {
            return new Permission
            {
                Name = name,
                AssignedScopes = scopes.Select(x => new PermissionScope { Type = x.Type, Scope = x.Scope }).ToList(),
            };
        }

        public static Role Role(string name, params Permission[] permissions)
        {
            return new Role { Name = name, Permissions = permissions.ToList() };
        }

        public static Role[] Roles(params string[] names)
        {
            return names.Select(x => Role(x)).ToArray();
        }
    }
}
