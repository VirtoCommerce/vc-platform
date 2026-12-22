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

`Create()` returns an `IScopedService<T>`. Its `Service` property is the resolved instance; disposing the wrapper disposes the scope, and with it the service and everything else the scope created. `await using` works as well. `IScopedService<T>.ServiceProvider` resolves further services from the same scope when two services must share it, for example a `UserManager<ApplicationUser>` and the `RoleManager<Role>` it works with.

The same operation is available from startup code through `IServiceScopeFactory.CreateScopedService<T>()` and `IServiceProvider.CreateScopedService<T>()`.

Unit tests of a consumer can hand it a wrapper created without a scope. Such a wrapper owns the instance itself: disposing it disposes the instance when it is disposable, and nothing else.

```csharp
var factory = new Mock<IScopedFactory<ICatalogRepository>>();
factory.Setup(x => x.Create()).Returns(() => new ScopedService<ICatalogRepository>(repositoryMock.Object));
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

Each operation (`GetAsync`, `SaveChangesAsync`, `DeleteAsync`, `SearchAsync`, `GetByOuterIdsAsync`) creates the repository in a scope of its own and disposes the scope when the operation ends.

## Compatibility with the `Func<T>` signatures

The generic bases keep their `Func<IRepository>` constructors, marked `[Obsolete]`. They delegate to the new constructor through `DelegateScopedFactory<T>`, which turns a `Func<T>` into an `IScopedFactory<T>`:

```csharp
IScopedFactory<ICatalogRepository> factory = new DelegateScopedFactory<ICatalogRepository>(() => repositoryMock.Object);
```

A service that still passes a `Func<T>` to `base(...)` keeps binding at runtime, so already-built modules and customizations are unaffected. Rebuilt, it gets the deprecation warning until it passes an `IScopedFactory<T>` instead. A `base(null, ...)` call no longer compiles, because `null` fits both constructors: cast it to the parameter type you mean.

## Legacy `Func<T>` factories

Older code injects `Func<ICatalogRepository>` or `Func<UserManager<ApplicationUser>>` and calls `using var repository = _repositoryFactory();`. Those factories are written as `provider.CreateScope().ServiceProvider.GetService<T>()`: nothing owns the scope they create, so the scope and every service in it stay alive until the returned instance is garbage collected, and a misconfigured `T` comes back as `null` instead of failing at the call. The registrations are kept for compatibility. Move a consumer to `IScopedFactory<T>` when you touch it, and do not register new factories in that shape.
