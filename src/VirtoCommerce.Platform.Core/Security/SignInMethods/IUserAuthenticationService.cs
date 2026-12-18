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
    /// Stores the schemes of the user in one transaction: adds or updates a scheme for each method given, removes the
    /// stored schemes of the methods to reset, so that they follow the defaults of the account type again, and keeps the
    /// other ones.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="schemes">The schemes to add or update.</param>
    /// <param name="resetNames">The methods whose stored schemes to remove; a method also given in <paramref name="schemes"/> is stored, not reset.</param>
    Task SaveUserSchemesAsync(string userId, IList<UserAuthenticationScheme> schemes, IList<string> resetNames = null);
}
