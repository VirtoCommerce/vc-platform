using Microsoft.Extensions.DependencyInjection;

namespace VirtoCommerce.Platform.Core.Common;

public class ScopedFactory<T>(IServiceScopeFactory scopeFactory) : IScopedFactory<T>
    where T : class
{
    public IScopedService<T> Create()
    {
        return scopeFactory.CreateScopedService<T>();
    }
}
