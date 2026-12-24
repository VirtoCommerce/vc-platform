using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.Caching;
using VirtoCommerce.Platform.Security.Model;
using VirtoCommerce.Platform.Security.Repositories;

namespace VirtoCommerce.Platform.Security.SignInMethods;

public class UserAuthenticationService(
    Func<ISecurityRepository> repositoryFactory,
    IPlatformMemoryCache memoryCache,
    IEventPublisher eventPublisher)
    : IUserAuthenticationService
{
    public virtual async Task<IList<UserAuthenticationScheme>> GetUserSchemesAsync(string userId, bool clone = true)
    {
        if (string.IsNullOrEmpty(userId))
        {
            return [];
        }

        var cacheKey = CacheKey.With(GetType(), nameof(GetUserSchemesAsync), userId);

        var schemes = await memoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheEntry =>
        {
            cacheEntry.AddExpirationToken(UserAuthenticationSchemeCacheRegion.CreateChangeTokenForKey(userId));

            using var repository = repositoryFactory();

            var entities = await repository.UserAuthenticationSchemes
                .Where(x => x.UserId == userId)
                .AsNoTracking()
                .ToListAsync();

            return entities
                .Select(x => x.ToModel(AbstractTypeFactory<UserAuthenticationScheme>.TryCreateInstance()))
                .OrderBy(x => x.Name)
                .ToList();
        });

        // The cached list is shared: callers that may change the schemes get their own copies
        return clone ? schemes.Select(x => x.CloneTyped()).ToList() : schemes;
    }

    public virtual async Task SaveUserSchemesAsync(string userId, IList<UserAuthenticationScheme> schemes, IList<string> resetNames = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);

        var changedSchemes = GetChangedSchemes(schemes);
        var resetMethodNames = GetResetMethodNames(resetNames, changedSchemes);
        if (changedSchemes.Count == 0 && resetMethodNames.Count == 0)
        {
            return;
        }

        var pkMap = new PrimaryKeyResolvingMap();

        using (var repository = repositoryFactory())
        {
            var storedEntities = await repository.UserAuthenticationSchemes
                .Where(x => x.UserId == userId)
                .ToListAsync();

            var resetEntities = storedEntities
                .Where(x => resetMethodNames.Exists(name => name.EqualsIgnoreCase(x.Name)))
                .ToList();

            if (changedSchemes.Count == 0 && resetEntities.Count == 0)
            {
                return;
            }

            StoreSchemes(repository, userId, storedEntities, changedSchemes, pkMap);

            foreach (var entity in resetEntities)
            {
                repository.Remove(entity);
            }

            await repository.UnitOfWork.CommitAsync();
            pkMap.ResolvePrimaryKeys();
        }

        UserAuthenticationSchemeCacheRegion.ExpireTokenForKey(userId);

        await eventPublisher.Publish(new UserAuthenticationSchemesChangedEvent(userId, await GetUserSchemesAsync(userId)));
    }

    /// <summary>
    /// The schemes to store: one per method name, whatever the case, and none without a name.
    /// </summary>
    protected virtual List<UserAuthenticationScheme> GetChangedSchemes(IList<UserAuthenticationScheme> schemes)
    {
        return (schemes ?? [])
            .Where(x => !string.IsNullOrEmpty(x?.Name))
            .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// The methods to reset: a method both stored and reset is stored.
    /// </summary>
    protected virtual List<string> GetResetMethodNames(IList<string> resetNames, IList<UserAuthenticationScheme> changedSchemes)
    {
        return (resetNames ?? [])
            .Where(x => !string.IsNullOrEmpty(x) && !changedSchemes.Any(scheme => scheme.Name.EqualsIgnoreCase(x)))
            .ToList();
    }

    /// <summary>
    /// Updates the stored scheme of each method given, or adds one.
    /// </summary>
    protected virtual void StoreSchemes(ISecurityRepository repository, string userId, IList<UserAuthenticationSchemeEntity> storedEntities,
        IList<UserAuthenticationScheme> schemes, PrimaryKeyResolvingMap pkMap)
    {
        foreach (var scheme in schemes)
        {
            scheme.UserId = userId;

            var entity = AbstractTypeFactory<UserAuthenticationSchemeEntity>.TryCreateInstance().FromModel(scheme, pkMap);
            var storedEntity = storedEntities.FirstOrDefault(x => x.Name.EqualsIgnoreCase(scheme.Name));
            if (storedEntity != null)
            {
                entity.Patch(storedEntity);
            }
            else
            {
                entity.Id = null;
                repository.Add(entity);
            }
        }
    }
}
