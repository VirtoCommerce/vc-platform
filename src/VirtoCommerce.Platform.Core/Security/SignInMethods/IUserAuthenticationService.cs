using System.Collections.Generic;
using System.Threading.Tasks;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

/// <summary>
/// The sign-in methods enabled or disabled for a user.
/// </summary>
public interface IUserAuthenticationService
{
    /// <summary>
    /// The stored schemes of the user; a method without a scheme follows the defaults of the account type
    /// (<see cref="SignInMethodDefaultsOptions"/>), and is enabled when they say nothing.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="clone">False returns the cached schemes themselves, for a caller that only reads them: never change them.</param>
    Task<IList<UserAuthenticationScheme>> GetUserSchemesAsync(string userId, bool clone = true);

    /// <summary>
    /// Stores the schemes of the user: adds or updates a scheme for each method given, and keeps the other ones.
    /// </summary>
    Task SaveUserSchemesAsync(string userId, IList<UserAuthenticationScheme> schemes);

    /// <summary>
    /// Removes the stored schemes of the user for the methods given, so that they follow the defaults of the account type again.
    /// </summary>
    Task DeleteUserSchemesAsync(string userId, IList<string> names);
}
