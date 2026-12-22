# Working with User Manager

VirtoCommerce security system is fully based on ASP.Net Identity framework. All security services are derived from Identity classes and extend its functionality.<br><br>Identity User Manager is a class used for managing security accounts with no direct access to the security DB context. In VirtoCommerce, it has a custom implementation, **VirtoCommerce.Platform.Web.Security.CustomUserManager**. Role Manager has a custom implementation as well: **VirtoCommerce.Platform.Web.Security.CustomRoleManager**.

## Injection
The custom User Manager is registered in the DI as the **UserManager<ApplicationUser>** type, with a scoped lifetime:

```csharp
services.TryAddScoped<UserManager<ApplicationUser>, CustomUserManager>();
```

To prevent multithread problems, get the User Manager through a factory. The platform registers `IScopedFactory<T>` once as an open generic, so `IScopedFactory<UserManager<ApplicationUser>>` can be injected anywhere without further registration. See [Resolving scoped services outside a request](../techniques/resolving-scoped-services-outside-a-request.md) for the general pattern.

The older `Func<UserManager<ApplicationUser>>` and `Func<RoleManager<Role>>` registrations are still present for compatibility, but they do not release the scope they create, so prefer `IScopedFactory<T>` in new code.

You can create a specific User Manager implementation by creating a class inherited from **CustomUserManager** or **AspNetUserManager<ApplicationUser>** directly and registering it in the DI in your own module:

```csharp
public void Initialize(IServiceCollection serviceCollection) 
{
  ...
  serviceCollection.AddScoped<UserManager<ApplicationUser>, MyCustomUserManager>();
  ...
}
```

**CustomRoleManager** is registered in the same way.

## Usage
Add `IScopedFactory<T>` to your service constructor. Each `Create()` call resolves the manager in a DI scope of its own; disposing the returned `IScopedService<T>` releases the manager together with its security `DbContext`. Take the role manager from the same scope, so that both work on the same `DbContext`:

```csharp
    public class MyCoolService
    {
        private readonly IScopedFactory<UserManager<ApplicationUser>> _userManagerFactory;

        public MyCoolService(IScopedFactory<UserManager<ApplicationUser>> userManagerFactory)
        {
            _userManagerFactory = userManagerFactory;
        }

        public async Task DoMyCoolWork()
        {
            using var scopedUserManager = _userManagerFactory.Create();
            var userManager = scopedUserManager.Service;
            var roleManager = scopedUserManager.ServiceProvider.GetRequiredService<RoleManager<Role>>();

            var user = await userManager.FindByNameAsync("admin");
            ...
        }
    }
```

## Recommendations

In common cases, you do not need to get user or role manager directly by type. Use factories to create a manager just before an operation.

## References

Check out these articles for more information on user and role management:

+ https://docs.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.usermanager-1?view=aspnetcore-6.0
+ https://docs.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.rolemanager-1?view=aspnetcore-6.0
+ https://codewithmukesh.com/blog/user-management-in-aspnet-core-mvc/
