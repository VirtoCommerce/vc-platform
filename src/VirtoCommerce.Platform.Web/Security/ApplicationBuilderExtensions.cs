using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.Handlers;
using VirtoCommerce.Platform.Security.SignInLog;

namespace VirtoCommerce.Platform.Web.Security
{
    public static class ApplicationBuilderExtensions
    {
        public static IApplicationBuilder UsePlatformPermissions(this IApplicationBuilder appBuilder)
        {
            //Register PermissionScope type itself to prevent Json serialization error due that fact that will be taken from other derived from PermissionScope type (first in registered types list) in PolymorphJsonContractResolver
            AbstractTypeFactory<PermissionScope>.RegisterType<PermissionScope>();

            var permissionsProvider = appBuilder.ApplicationServices.GetRequiredService<IPermissionsRegistrar>();
            permissionsProvider.RegisterPermissions(PlatformConstants.Security.Permissions.AllPermissions.Select(x => new Permission() { GroupName = "Platform", Name = x }).ToArray());

            // Role assignment can be limited to roles (by name) and to the account types of the users
            AbstractTypeFactory<PermissionScope>.RegisterType<RoleScope>();
            AbstractTypeFactory<PermissionScope>.RegisterType<AccountTypeScope>();
            permissionsProvider.WithAvailabeScopesForPermission(PlatformConstants.Security.Permissions.SecurityUpdateRole, new RoleScope(), new AccountTypeScope());

            // Sign-in methods and keys can be managed for users of some account types only
            permissionsProvider.WithAvailabeScopesForPermission(PlatformConstants.Security.Permissions.SecurityUpdateSignInMethods, new AccountTypeScope());
            permissionsProvider.WithAvailabeScopesForPermission(PlatformConstants.Security.Permissions.SecurityUpdateSignInKeys, new AccountTypeScope());
            // So can setting the password and changing the email of other users
            permissionsProvider.WithAvailabeScopesForPermission(PlatformConstants.Security.Permissions.SecurityUpdatePassword, new AccountTypeScope());
            permissionsProvider.WithAvailabeScopesForPermission(PlatformConstants.Security.Permissions.SecurityUpdateEmail, new AccountTypeScope());
            return appBuilder;
        }

        public static IApplicationBuilder UseSecurityHandlers(this IApplicationBuilder appBuilder)
        {
            appBuilder.RegisterEventHandler<UserChangedEvent, UserApiKeyActualizeEventHandler>();

            appBuilder.RegisterEventHandler<UserChangedEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserPasswordChangedEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserResetPasswordEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserChangedPasswordEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserLoginEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserLogoutEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserRoleAddedEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserAuthenticationSchemesChangedEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserSignInKeyRemovedEvent, LogChangesUserChangedEventHandler>();
            appBuilder.RegisterEventHandler<UserRoleRemovedEvent, LogChangesUserChangedEventHandler>();

            appBuilder.RegisterEventHandler<UserSignInAttemptEvent, LogUserSignInEventHandler>();

            appBuilder.RegisterEventHandler<UserChangedEvent, RevokeUserTokenEventHandler>();

            return appBuilder;
        }

        /// <summary>
        /// Checks the sign-in method defaults of the account types against the sign-in methods of the platform: a name
        /// that matches no method is reported, and defaults that disable every method of an account type stop the
        /// startup, because they would lock out every account of the type without a setting of its own.
        /// </summary>
        public static async Task<IApplicationBuilder> UseSignInMethodDefaultsValidationAsync(this IApplicationBuilder appBuilder)
        {
            var options = appBuilder.ApplicationServices.GetService<IOptions<SignInMethodDefaultsOptions>>()?.Value;
            if (options?.AccountTypes == null || options.AccountTypes.Count == 0)
            {
                return appBuilder;
            }

            var logger = appBuilder.ApplicationServices.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(SignInMethodDefaultsOptions));

            using var scope = appBuilder.ApplicationServices.CreateScope();
            var signInMethodService = scope.ServiceProvider.GetRequiredService<ISignInMethodService>();
            var methodNames = (await signInMethodService.GetSignInMethodsAsync())
                .Select(x => x.Name)
                .Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var (accountType, methods) in options.AccountTypes)
            {
                foreach (var name in (methods?.Keys.ToList() ?? []).Where(x => !methodNames.Exists(m => m.EqualsIgnoreCase(x))))
                {
                    logger.LogWarning("{Section}:{AccountType}:{Method} matches no sign-in method of the platform ({Methods}); the value has no effect.",
                        SignInMethodDefaultsOptions.SectionName, accountType, name, string.Join(", ", methodNames));
                }

                if (methodNames.Count > 0 && methodNames.TrueForAll(m => options.GetValue(accountType, m) == false))
                {
                    throw new InvalidOperationException(
                        $"{SignInMethodDefaultsOptions.SectionName}:{accountType} disables every sign-in method ({string.Join(", ", methodNames)}): " +
                        "no account of the type without a setting of its own could sign in. Enable at least one method.");
                }
            }

            return appBuilder;
        }

        public static IApplicationBuilder UseAccountLockoutMiddleware(this IApplicationBuilder appBuilder, string identityCookieName)
        {
            appBuilder.Use(async (context, next) =>
            {
                if (context.User.Identity?.IsAuthenticated == true &&
                    context.Request.Cookies.ContainsKey(identityCookieName))
                {
                    var userManager = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
                    var user = await userManager.GetUserAsync(context.User);

                    if (user != null && await userManager.IsLockedOutAsync(user))
                    {
                        await context.SignOutAsync(IdentityConstants.ApplicationScheme);
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }
                }

                await next();
            });

            return appBuilder;
        }
    }
}
