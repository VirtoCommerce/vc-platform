using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

public interface ISignInMethodService
{
    Task<IList<SignInMethod>> GetSignInMethodsAsync(ApplicationUser user = null);

    Task<IdentityResult> RenameKeyAsync(ApplicationUser user, string signInMethodName, string keyId, string name);

    Task<IdentityResult> DeleteKeyAsync(ApplicationUser user, string signInMethodName, string keyId);

    /// <summary>
    /// Removes a sign-in key of a user on behalf of another user, such as a security officer who unlinks an SSO login
    /// or revokes a passkey. Unlike <see cref="DeleteKeyAsync"/>, the last key of the user can be removed.
    /// </summary>
    Task<IdentityResult> RemoveUserKeyAsync(ApplicationUser user, string signInMethodName, string keyId)
    {
        return DeleteKeyAsync(user, signInMethodName, keyId);
    }
}
