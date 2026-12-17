using System.Collections.Generic;
using System.Threading.Tasks;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

/// <summary>
/// The sign-in methods enabled or disabled for a user.
/// </summary>
public interface IUserAuthenticationService
{
    /// <summary>
    /// The stored schemes of the user; a method without a scheme is enabled.
    /// </summary>
    Task<IList<UserAuthenticationScheme>> GetUserSchemesAsync(string userId);

    /// <summary>
    /// Stores the schemes of the user: adds or updates a scheme for each method given, and keeps the other ones.
    /// </summary>
    Task SaveUserSchemesAsync(string userId, IList<UserAuthenticationScheme> schemes);
}
