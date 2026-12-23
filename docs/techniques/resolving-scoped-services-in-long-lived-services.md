# Resolving scoped services in long-lived services

A singleton, and any service that a singleton holds, lives longer than a DI scope, so a scoped service such as a repository or `UserManager<ApplicationUser>` must not be injected into it through the constructor: the singleton would keep using the service after its scope is disposed. Event handlers are long-lived too: the platform resolves each of them once from the root service provider.

## `IScopedFactory<T>`

Inject `IScopedFactory<T>` for the service you need. The platform registers it once as an open generic, so no per-type registration is needed in your module:

```csharp
public class MyService(IScopedFactory<IMyRepository> repositoryFactory)
{
    public async Task DoWork()
    {
        await using var scopedRepository = repositoryFactory.Create();
        var entities = scopedRepository.Service.GetMyEntities();
        ...
    }
}
```

`Create()` returns an `IScopedService<T>`. Its `Service` property is the resolved instance; disposing the wrapper disposes the scope, and with it the service and everything else the scope created. When several services must share one scope, for example a `UserManager<ApplicationUser>` and the `RoleManager<Role>` it works with, create the scope yourself with `IServiceScopeFactory.CreateAsyncScope()` and resolve both from it.

The same operation is available from startup code through `IServiceScopeFactory.CreateScopedService<T>()` and `IServiceProvider.CreateScopedService<T>()`.

Unit tests of a consumer can hand it a factory that wraps a test double without a scope. `DelegateScopedFactory<T>` turns a `Func<T>` into an `IScopedFactory<T>`; each wrapper it creates owns the instance itself, so disposing the wrapper disposes the instance when it is disposable, and nothing else:

```csharp
IScopedFactory<IMyRepository> factory = new DelegateScopedFactory<IMyRepository>(() => repositoryMock.Object);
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

Older code injects `Func<IMyRepository>` or `Func<UserManager<ApplicationUser>>` and calls `using var repository = _repositoryFactory();`. Those factories are written as `provider.CreateScope().ServiceProvider.GetService<T>()`: nothing owns the scope they create, so the scope and every service in it stay alive until the returned instance is garbage collected, and a misconfigured `T` comes back as `null` instead of failing at the call. The registrations are kept for compatibility. Move a consumer to `IScopedFactory<T>` when you touch it, and do not register new factories in that shape.
