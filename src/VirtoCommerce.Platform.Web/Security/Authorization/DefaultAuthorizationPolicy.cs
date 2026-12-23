using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core;

namespace VirtoCommerce.Platform.Web.Security.Authorization;

internal static class DefaultAuthorizationPolicy
{
    public static AuthorizationPolicy Create(bool allowApiAccessForCustomers)
    {
        return new AuthorizationPolicyBuilder(PlatformConstants.Security.AuthenticationSchemes.MixedScheme)
            .RequireAuthenticatedUser()
            // Customer user can get token, but can't use any API where auth is needed
            .RequireAssertion(context =>
                allowApiAccessForCustomers ||
                !context.User.HasClaim(OpenIddictConstants.Claims.Role, PlatformConstants.Security.SystemRoles.Customer))
            .Build();
    }
}
