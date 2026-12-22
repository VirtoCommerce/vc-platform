# Resolving scoped services outside a request

Singletons, event handlers and background jobs have no request scope, so a scoped service such as a `DbContext`-backed repository or `UserManager<ApplicationUser>` cannot be injected into them directly. Such a service has to be created in a DI scope of its own, and that scope has to be released when the work is done.

## `IScopedFactory<T>`

Inject `IScopedFactory<T>` for the service you need. The platform registers it once as an open generic, so no per-type registration is needed in your module:

```csharp
public class MyService(IScopedFactory<ICatalogRepository> repositoryFactory)
{
    public async Task DoWork()
    {
        using var scoped = repositoryFactory.Create();
        var repository = scoped.Service;
        ...
    }
}
```

`Create()` returns an `IScopedService<T>`. Its `Service` property is the resolved instance; disposing the wrapper disposes the scope, and with it the service and everything else the scope created. `await using` works as well. When several services must share one scope, for example a `UserManager<ApplicationUser>` and the `RoleManager<Role>` it works with, create the scope yourself with `IServiceScopeFactory.CreateAsyncScope()` and resolve both from it.

The same operation is available from startup code through `IServiceScopeFactory.CreateScopedService<T>()` and `IServiceProvider.CreateScopedService<T>()`.

Unit tests of a consumer can hand it a factory that wraps a test double without a scope. `DelegateScopedFactory<T>` turns a `Func<T>` into an `IScopedFactory<T>`; each wrapper it creates owns the instance itself, so disposing the wrapper disposes the instance when it is disposable, and nothing else:

```csharp
IScopedFactory<ICatalogRepository> factory = new DelegateScopedFactory<ICatalogRepository>(() => repositoryMock.Object);
```

## Generic CRUD and search services

`CrudService`, `SearchService` and `OuterEntityService` take an `IScopedFactory<IRepository>`. The factory is covariant, so a module service passes the factory of its own repository type to the base constructor:

```csharp
public class MyEntityService(
    IScopedFactory<IMyRepository> repositoryFactory,
    IPlatformMemoryCache platformMemoryCache,
    IEventPublisher eventPublisher)
    : CrudService<MyEntity, MyEntityEntity, MyEntityChangingEvent, MyEntityChangedEvent>(repositoryFactory, platformMemoryCache, eventPublisher)
{
    ...
}
```

Each operation that reaches the data source (`GetAsync` and `SearchAsync` on a cache miss, `SaveChangesAsync`, `DeleteAsync`, `GetByOuterIdsAsync`) creates the repository in a scope of its own and disposes the scope when the operation ends.

## Compatibility of the `Func<IRepository>` constructors

The generic bases keep their `Func<IRepository>` constructors; they wrap the `Func<T>` in a `DelegateScopedFactory<T>` and forward to the new constructor. A service that still passes a `Func<T>` to `base(...)` keeps compiling and working as before, and so does a module built against an earlier platform version, but the scope its legacy factory creates is still left to the garbage collector: pass an `IScopedFactory<T>` to release it. A `base(null, ...)` call no longer compiles, because `null` fits both constructors: cast it to the parameter type you mean.

## Legacy `Func<T>` factories

Older code injects `Func<ICatalogRepository>` or `Func<UserManager<ApplicationUser>>` and calls `using var repository = _repositoryFactory();`. Those factories are written as `provider.CreateScope().ServiceProvider.GetService<T>()`: nothing owns the scope they create, so the scope and every service in it stay alive until the returned instance is garbage collected, and a misconfigured `T` comes back as `null` instead of failing at the call. The registrations are kept for compatibility. Move a consumer to `IScopedFactory<T>` when you touch it, and do not register new factories in that shape.
