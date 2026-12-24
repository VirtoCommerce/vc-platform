# Working with User Manager

VirtoCommerce security system is fully based on ASP.Net Identity framework. All security services are derived from Identity classes and extend its functionality.<br><br>Identity User Manager is a class used for managing security accounts with no direct access to the security DB context. In VirtoCommerce, it has a custom implementation, **VirtoCommerce.Platform.Web.Security.CustomUserManager**. Role Manager has a custom implementation as well: **VirtoCommerce.Platform.Web.Security.CustomRoleManager**.

## Injection
The custom User Manager is registered in the DI as the **UserManager<ApplicationUser>** type, with a scoped lifetime:

```csharp
services.TryAddScoped<UserManager<ApplicationUser>, CustomUserManager>();
```

To prevent multithread problems, get the User Manager through a factory. The platform registers `IScopedFactory<T>` once as an open generic, so `IScopedFactory<UserManager<ApplicationUser>>` can be injected anywhere without further registration. See [Resolving scoped services in long-lived services](../techniques/resolving-scoped-services-in-long-lived-services.md) for the general pattern.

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
Add `IScopedFactory<T>` to your service constructor. Each `Create()` call resolves the manager in a DI scope of its own; disposing the returned `IScopedService<T>` releases the manager together with its security `DbContext`:

```csharp
    public class MyService(IScopedFactory<UserManager<ApplicationUser>> userManagerFactory)
    {
        public async Task DoMyWork()
        {
            using var userManager = userManagerFactory.Create();
            var user = await userManager.Value.FindByNameAsync("admin");
            ...
        }
    }
```

## Locking a user

Do not lock a user by setting `LockoutEnd` through `UserManager`. A lockout applied that way, including the one Identity applies after failed password attempts, leaves the user's sessions alive. To lock a user on purpose, for example from an admin action, a background job or a module, use `IUserLockoutService`:

```csharp
var result = await userLockoutService.LockAsync(user);
```

`LockAsync` locks the user permanently and terminates all their sessions. If the lock is rejected, the result is failed and no session is touched. If the user is locked but some sessions could not be terminated, the result is failed with the error code `CommonErrorDescriber.SessionsNotTerminatedCode`, and the call can be repeated. `UnlockAsync` removes the lock and resets the failed access count; sessions are not touched.

Identity locks only an account whose lockout is on (`LockoutEnabled`). Accounts created before lockout was on by default, such as the first `admin`, can have it off: `LockAsync` fails for them with the error code `UserLockoutNotEnabled`, and failed sign-in attempts never lock them. Turn lockout on with `UserManager.SetLockoutEnabledAsync(user, true)` before locking. Lockout limits come from `IdentityOptions:Lockout` (by default, 10 failed attempts lock the account for 30 minutes).

`IUserLockoutService` is registered with a scoped lifetime. A consumer without a request scope, such as a singleton, injects `IScopedFactory<IUserLockoutService>` as described above.

### Lock and lockout through the REST API

All three endpoints require the `platform:security:update` permission, and managing an administrator's account also requires `platform:security:update:administrator`:

| Endpoint | What it does |
|---|---|
| `POST api/platform/security/users/{id}/lock` | Locks the account permanently and terminates its sessions. An account with lockout off gets lockout turned on first. |
| `POST api/platform/security/users/{id}/unlock` | Removes the lock and resets the failed access count. |
| `PUT api/platform/security/users/{id}/lockout` | Body `{ "enabled": true }` or `{ "enabled": false }`: turns lockout on or off for the account. With lockout off, the account is never locked out and a lock it has is not applied. Turning lockout off takes the brute-force protection off the account, so it is refused (403) unless the caller is an administrator (an identity limited by `limited_permissions` is not), the account is not the caller's own, and the account is not locked now (unlock it first). Every change is logged as a warning and in the user's operation log. |

`PUT api/platform/security/users` does not change `LockoutEnabled` or `LockoutEnd` unless `Authorization:AllowUpdateProtectedUserFields` is on: use the endpoints above.

## Recommendations

In common cases, you do not need to get user or role manager directly by type. Use factories to create a manager just before an operation.

## References

Check out these articles for more information on user and role management:

+ https://docs.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.usermanager-1?view=aspnetcore-6.0
+ https://docs.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.rolemanager-1?view=aspnetcore-6.0
+ https://codewithmukesh.com/blog/user-management-in-aspnet-core-mvc/
