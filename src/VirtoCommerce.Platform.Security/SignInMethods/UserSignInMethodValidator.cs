using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.SignInMethods;

/// <summary>
/// A method is allowed unless a scheme stored for the user disables it.
/// </summary>
public class UserSignInMethodValidator(IUserAuthenticationService userAuthenticationService) : IUserSignInMethodValidator
{
    public virtual async Task<bool> IsAllowedAsync(ApplicationUser user, string signInMethodName)
    {
        if (user == null || string.IsNullOrEmpty(user.Id) || string.IsNullOrEmpty(signInMethodName))
        {
            return true;
        }

        var schemes = await userAuthenticationService.GetUserSchemesAsync(user.Id);
        var scheme = schemes.FirstOrDefault(x => x.Name.EqualsIgnoreCase(signInMethodName));

        return scheme?.IsActive ?? true;
    }
}
