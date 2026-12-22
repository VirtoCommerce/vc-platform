using System;

namespace VirtoCommerce.Platform.Core.Common;

public interface IScopedService<out T> : IDisposable, IAsyncDisposable
    where T : class
{
    T Service { get; }

    IServiceProvider ServiceProvider { get; }
}
