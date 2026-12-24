using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security.SignInMethods;

public class SignInMethodService(
    IEnumerable<ISignInMethodProvider> providers,
    IUserSignInMethodValidator signInMethodValidator = null)
    : ISignInMethodService
{
    public virtual async Task<IList<SignInMethod>> GetSignInMethodsAsync(ApplicationUser user = null)
    {
        var signInMethods = await GetProviderSignInMethodsAsync(user);

        if (user != null && signInMethodValidator != null)
        {
            foreach (var method in signInMethods.Select(x => x.Method))
            {
                method.IsActive = await signInMethodValidator.IsAllowedAsync(user, method.Name);

                // A disabled method gets no new keys; the keys it has can still be removed
                if (!method.IsActive)
                {
                    method.CanCreateKey = false;
                }
            }
        }

        return signInMethods
            .Select(x => x.Method)
            .OrderByDescending(x => x.Priority)
            .ThenBy(x => x.DisplayName)
            .ToList();
    }

    public virtual async Task<IdentityResult> RenameKeyAsync(ApplicationUser user, string signInMethodName, string keyId, string name)
    {
        var signInMethods = await GetProviderSignInMethodsAsync(user);
        var (key, method, provider) = FindKey(signInMethods, signInMethodName, keyId);

        if (key == null)
        {
            return KeyNotFound();
        }

        return await provider.RenameKeyAsync(user, method.Name, keyId, name);
    }

    public virtual async Task<IdentityResult> DeleteKeyAsync(ApplicationUser user, string signInMethodName, string keyId)
    {
        var signInMethods = await GetProviderSignInMethodsAsync(user);
        var (key, method, provider) = FindKey(signInMethods, signInMethodName, keyId);

        if (key == null)
        {
            return KeyNotFound();
        }

        if (await IsLastSignInKeyAsync(user, signInMethods, method))
        {
            return IdentityResult.Failed(SignInMethodErrorDescriber.LastSignInKey());
        }

        return await provider.DeleteKeyAsync(user, method.Name, keyId);
    }

    /// <summary>
    /// Whether deleting a key of the method would leave the user no key to sign in with: it is the user's only key, or
    /// the method is enabled for the user and it is the only key of an enabled method. Keys of disabled methods do not
    /// count, since they do not let the user sign in.
    /// </summary>
    protected virtual async Task<bool> IsLastSignInKeyAsync(ApplicationUser user, IList<ProviderSignInMethod> signInMethods, SignInMethod method)
    {
        if (signInMethods.Sum(x => x.Method.Keys?.Count ?? 0) == 1)
        {
            return true;
        }

        if (signInMethodValidator == null || !await signInMethodValidator.IsAllowedAsync(user, method.Name))
        {
            return false;
        }

        var activeKeyCount = 0;
        foreach (var signInMethod in signInMethods.Select(x => x.Method).Where(x => x.Keys?.Count > 0))
        {
            if (await signInMethodValidator.IsAllowedAsync(user, signInMethod.Name))
            {
                activeKeyCount += signInMethod.Keys.Count;
            }
        }

        return activeKeyCount == 1;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Calls the method's provider directly, not <see cref="DeleteKeyAsync"/> (which keeps the last key): an override of
    /// <see cref="DeleteKeyAsync"/> does not apply here.
    /// </remarks>
    public virtual async Task<IdentityResult> RemoveUserKeyAsync(ApplicationUser user, string signInMethodName, string keyId)
    {
        var signInMethods = await GetProviderSignInMethodsAsync(user);
        var (key, method, provider) = FindKey(signInMethods, signInMethodName, keyId);

        if (key == null || !method.CanDeleteKey)
        {
            return KeyNotFound();
        }

        return await provider.DeleteKeyAsync(user, method.Name, keyId);
    }

    protected virtual async Task<IList<ProviderSignInMethod>> GetProviderSignInMethodsAsync(ApplicationUser user)
    {
        var result = new List<ProviderSignInMethod>();

        // Providers are called one by one because some of them query the same scoped DbContext, which does not support parallel queries
        foreach (var provider in providers)
        {
            var signInMethods = await provider.GetSignInMethodsAsync(user);
            result.AddRange(signInMethods.Select(method => new ProviderSignInMethod(provider, method)));
        }

        return result;
    }

    protected virtual (SignInKey Key, SignInMethod Method, ISignInMethodProvider Provider) FindKey(IList<ProviderSignInMethod> signInMethods, string signInMethodName, string keyId)
    {
        foreach (var signInMethod in signInMethods.Where(x => x.Method.Name.EqualsIgnoreCase(signInMethodName)))
        {
            var key = signInMethod.Method.Keys?.FirstOrDefault(x => x.Id == keyId);
            if (key != null)
            {
                return (key, signInMethod.Method, signInMethod.Provider);
            }
        }

        return (null, null, null);
    }

    protected virtual IdentityResult KeyNotFound()
    {
        return IdentityResult.Failed(SignInMethodErrorDescriber.SignInKeyNotFound());
    }

    protected sealed record ProviderSignInMethod(ISignInMethodProvider Provider, SignInMethod Method);
}
