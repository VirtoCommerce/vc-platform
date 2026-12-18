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

    public virtual async Task SaveUserSchemesAsync(string userId, IList<UserAuthenticationScheme> schemes)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);

        var changedSchemes = (schemes ?? [])
            .Where(x => !string.IsNullOrEmpty(x?.Name))
            .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (changedSchemes.Count == 0)
        {
            return;
        }

        var pkMap = new PrimaryKeyResolvingMap();

        using (var repository = repositoryFactory())
        {
            var storedEntities = await repository.UserAuthenticationSchemes
                .Where(x => x.UserId == userId)
                .ToListAsync();

            foreach (var scheme in changedSchemes)
            {
                scheme.UserId = userId;

                var storedEntity = storedEntities.FirstOrDefault(x => x.Name.EqualsIgnoreCase(scheme.Name));
                if (storedEntity != null)
                {
                    AbstractTypeFactory<UserAuthenticationSchemeEntity>.TryCreateInstance()
                        .FromModel(scheme, pkMap)
                        .Patch(storedEntity);
                }
                else
                {
                    var entity = AbstractTypeFactory<UserAuthenticationSchemeEntity>.TryCreateInstance().FromModel(scheme, pkMap);
                    entity.Id = null;
                    repository.Add(entity);
                }
            }

            await repository.UnitOfWork.CommitAsync();
            pkMap.ResolvePrimaryKeys();
        }

        UserAuthenticationSchemeCacheRegion.ExpireTokenForKey(userId);

        await eventPublisher.Publish(new UserAuthenticationSchemesChangedEvent(userId, await GetUserSchemesAsync(userId)));
    }

    public virtual async Task DeleteUserSchemesAsync(string userId, IList<string> names)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);

        var deletedNames = (names ?? [])
            .Where(x => !string.IsNullOrEmpty(x))
            .ToList();

        if (deletedNames.Count == 0)
        {
            return;
        }

        using (var repository = repositoryFactory())
        {
            var storedEntities = await repository.UserAuthenticationSchemes
                .Where(x => x.UserId == userId)
                .ToListAsync();

            var deletedEntities = storedEntities
                .Where(x => deletedNames.Exists(name => name.EqualsIgnoreCase(x.Name)))
                .ToList();

            if (deletedEntities.Count == 0)
            {
                return;
            }

            foreach (var entity in deletedEntities)
            {
                repository.Remove(entity);
            }

            await repository.UnitOfWork.CommitAsync();
        }

        UserAuthenticationSchemeCacheRegion.ExpireTokenForKey(userId);

        await eventPublisher.Publish(new UserAuthenticationSchemesChangedEvent(userId, await GetUserSchemesAsync(userId)));
    }
}
