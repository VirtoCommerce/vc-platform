using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.Caching;
using VirtoCommerce.Platform.Security.Exceptions;
using VirtoCommerce.Platform.Security.Model;
using VirtoCommerce.Platform.Security.Repositories;
using VirtoCommerce.Platform.Security.SignInMethods;

namespace VirtoCommerce.Platform.Security
{
    public class CustomUserManager : AspNetUserManager<ApplicationUser>
    {
        private readonly IPlatformMemoryCache _memoryCache;
        private readonly RoleManager<Role> _roleManager;
        private readonly IEventPublisher _eventPublisher;
        private readonly UserOptionsExtended _userOptionsExtended;
        private readonly Func<ISecurityRepository> _repositoryFactory;
        private readonly PasswordOptionsExtended _passwordOptionsExtended;
        private readonly IPasswordHasher<ApplicationUser> _passwordHasher;
        private readonly IServiceProvider _services;

        public CustomUserManager(IUserStore<ApplicationUser> store, IOptions<IdentityOptions> optionsAccessor, IPasswordHasher<ApplicationUser> passwordHasher,
            IOptions<UserOptionsExtended> userOptionsExtended,
            IEnumerable<IUserValidator<ApplicationUser>> userValidators, IEnumerable<IPasswordValidator<ApplicationUser>> passwordValidators,
            ILookupNormalizer keyNormalizer, IdentityErrorDescriber errors, IServiceProvider services,
            ILogger<UserManager<ApplicationUser>> logger, RoleManager<Role> roleManager, IPlatformMemoryCache memoryCache, IEventPublisher eventPublisher, Func<ISecurityRepository> repositoryFactory, IOptions<PasswordOptionsExtended> passwordOptionsExtended)
            : base(store, optionsAccessor, passwordHasher, userValidators, passwordValidators, keyNormalizer, errors, services, logger)
        {
            _memoryCache = memoryCache;
            _roleManager = roleManager;
            _eventPublisher = eventPublisher;
            _userOptionsExtended = userOptionsExtended.Value;
            _repositoryFactory = repositoryFactory;
            _passwordOptionsExtended = passwordOptionsExtended.Value;
            _passwordHasher = passwordHasher;
            _services = services;
        }

        public override async Task<ApplicationUser> FindByLoginAsync(string loginProvider, string providerKey)
        {
            var cacheKey = CacheKey.With(GetType(), nameof(FindByLoginAsync), loginProvider, providerKey);
            var user = await _memoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheEntry =>
            {
                var loadedUser = await base.FindByLoginAsync(loginProvider, providerKey);
                if (loadedUser is not null)
                {
                    await LoadUserDetailsAsync(loadedUser);
                    ConfigureCache(cacheEntry, loadedUser);
                }
                return loadedUser;
            }, cacheNullValue: false);

            return CloneUser(user);
        }

        public override async Task<ApplicationUser> FindByEmailAsync(string email)
        {
            var cacheKey = CacheKey.With(GetType(), nameof(FindByEmailAsync), email);
            var user = await _memoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheEntry =>
            {
                ApplicationUser loadedUser;

                try
                {
                    loadedUser = await base.FindByEmailAsync(email);
                }
                catch (InvalidOperationException ex) when (ex.StackTrace?.Contains("SingleOrDefault") == true)
                {
                    throw new DuplicateEmailException(email, ex);
                }

                if (loadedUser is not null)
                {
                    await LoadUserDetailsAsync(loadedUser);
                    ConfigureCache(cacheEntry, loadedUser);
                }
                return loadedUser;
            }, cacheNullValue: false);

            return CloneUser(user);
        }

        public override async Task<ApplicationUser> FindByNameAsync(string userName)
        {
            var cacheKey = CacheKey.With(GetType(), nameof(FindByNameAsync), userName);
            var user = await _memoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheEntry =>
            {
                var loadedUser = await base.FindByNameAsync(userName);
                if (loadedUser is not null)
                {
                    await LoadUserDetailsAsync(loadedUser);
                    ConfigureCache(cacheEntry, loadedUser);
                }
                return loadedUser;
            }, cacheNullValue: false);

            return CloneUser(user);
        }

        public override async Task<ApplicationUser> FindByIdAsync(string userId)
        {
            var cacheKey = CacheKey.With(GetType(), nameof(FindByIdAsync), userId);
            var user = await _memoryCache.GetOrCreateExclusiveAsync(cacheKey, async cacheEntry =>
            {
                var loadedUser = await base.FindByIdAsync(userId);
                if (loadedUser is not null)
                {
                    await LoadUserDetailsAsync(loadedUser);
                    ConfigureCache(cacheEntry, loadedUser);
                }
                return loadedUser;
            }, cacheNullValue: false);

            return CloneUser(user);
        }

        /// <summary>
        /// Returns a detached copy of a cached user. The cached instance is shared between requests and, right
        /// after a cache miss, is also tracked by the store's DbContext. Handing the instance itself out would
        /// let callers corrupt the cache by mutating it, and passing it back into <see cref="UpdateAsync"/> would
        /// silently drop role and login changes: <see cref="UpdateUserAsync"/> resolves the existing user through
        /// the same context (getting the very same instance back) and <see cref="LoadUserDetailsAsync"/> resets
        /// its Roles and Logins to the persisted state before the update diff runs.
        /// </summary>
        protected virtual ApplicationUser CloneUser(ApplicationUser user)
        {
            return user?.CloneTyped();
        }

        protected virtual void ConfigureCache(MemoryCacheEntryOptions cacheOptions, ApplicationUser user)
        {
            cacheOptions.AddExpirationToken(SecurityCacheRegion.CreateChangeTokenForUser(user));
        }

        public override async Task<IdentityResult> ResetPasswordAsync(ApplicationUser user, string token, string newPassword)
        {
            if (!await IsPasswordSignInAllowedAsync(user))
            {
                return IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled());
            }

            return await UpdatePasswordAsync(user, newPassword,
                (appUser, password) => base.ResetPasswordAsync(appUser, token, password),
                (userId, customPasswordHash) => new UserResetPasswordEvent(userId, customPasswordHash));
        }

        public override async Task<IdentityResult> ChangePasswordAsync(ApplicationUser user, string currentPassword, string newPassword)
        {
            if (!await IsPasswordSignInAllowedAsync(user))
            {
                return IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled());
            }

            return await UpdatePasswordAsync(user, newPassword,
                (appUser, password) => base.ChangePasswordAsync(appUser, currentPassword, password),
                (userId, customPasswordHash) => new UserChangedPasswordEvent(userId, customPasswordHash));
        }

        public override async Task<IdentityResult> AddPasswordAsync(ApplicationUser user, string password)
        {
            if (!await IsPasswordSignInAllowedAsync(user))
            {
                return IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled());
            }

            return await UpdatePasswordAsync(user, password, base.AddPasswordAsync,
                (userId, customPasswordHash) => new UserChangedPasswordEvent(userId, customPasswordHash));
        }

        /// <summary>
        /// Whether the Password sign-in method is enabled for the user: a password cannot be set, changed or reset for
        /// a user whose Password method is disabled.
        /// </summary>
        protected virtual async Task<bool> IsPasswordSignInAllowedAsync(ApplicationUser user)
        {
            var validator = _services?.GetService<IUserSignInMethodValidator>();
            if (validator == null || user == null)
            {
                return true;
            }

            var passwordLoginOptions = _services.GetService<IOptions<PasswordLoginOptions>>()?.Value ?? new PasswordLoginOptions();
            return await validator.IsAllowedAsync(user, passwordLoginOptions.AuthenticationType);
        }

        protected virtual async Task<IdentityResult> UpdatePasswordAsync<TEvent>(
            ApplicationUser user,
            string newPassword,
            Func<ApplicationUser, string, Task<IdentityResult>> updatePassword,
            Func<string, string, TEvent> buildEvent)
            where TEvent : class, IEvent
        {
            var previousPasswordChangedDate = user.LastPasswordChangedDate;
            user.LastPasswordChangedDate = DateTime.UtcNow;

            var result = await updatePassword(user, newPassword);
            if (result == IdentityResult.Success)
            {
                SecurityCacheRegion.ExpireUser(user);

                await SavePasswordHistory(user, newPassword);

                // Calculate password hash for external hash storage. This provided as workaround until password hash storage is implemented.
                var customPasswordHash = _passwordHasher.HashPassword(user, newPassword);
                var @event = buildEvent(user.Id, customPasswordHash);
                await _eventPublisher.Publish(@event);
            }
            else
            {
                user.LastPasswordChangedDate = previousPasswordChangedDate;
            }

            return result;
        }

        protected virtual async Task SavePasswordHistory(ApplicationUser user, string newPassword)
        {
            // Store password history entry
            if (_passwordOptionsExtended.PasswordHistory.GetValueOrDefault() > 0)
            {
                var userPasswordHistoryRecord = AbstractTypeFactory<UserPasswordHistoryEntity>.TryCreateInstance();
                userPasswordHistoryRecord.UserId = user.Id;
                userPasswordHistoryRecord.PasswordHash = PasswordHasher.HashPassword(user, newPassword);

                using var repository = _repositoryFactory();
                repository.Add(userPasswordHistoryRecord);
                await repository.UnitOfWork.CommitAsync();
            }
        }

        public override async Task<IdentityResult> DeleteAsync(ApplicationUser user)
        {
            // Find* methods return detached copies, but the store's context may already track the same user
            // (loaded there by the cache-miss path). Deleting the copy would make EF reject the operation
            // ("another instance with the same key value is already being tracked"), so resolve and delete
            // the store's own instance instead. Resolve by id only: the user-name fallback in
            // LoadExistingUser was added for UpdateUserAsync, and applied to a delete it removes whichever
            // account owns that name whenever the id belongs to no row.
            var existentUser = await LoadExistingUserById(user);

            //We cant delete not existing user
            if (existentUser is null)
            {
                //The cached lookups keep answering for a row that is already gone, so drop that entry too.
                SecurityCacheRegion.ExpireUser(user);

                return IdentityResult.Failed(ErrorDescriber.ConcurrencyFailure());
            }

            var changedEntries = new List<GenericChangedEntry<ApplicationUser>>
            {
                new(user, EntryState.Deleted),
            };
            await _eventPublisher.Publish(new UserChangingEvent(changedEntries));

            var result = await base.DeleteAsync(existentUser);
            if (result.Succeeded)
            {
                SecurityCacheRegion.ExpireUser(user);
                await _eventPublisher.Publish(new UserChangedEvent(changedEntries));
            }
            return result;
        }

        protected override async Task<IdentityResult> UpdateUserAsync(ApplicationUser user)
        {
            var newUser = user.CloneTyped();
            var existentUser = await LoadExistingUser(user);

            //We cant update not existing user
            if (existentUser is null)
            {
                return IdentityResult.Failed(ErrorDescriber.DefaultError());
            }

            var changedEntries = new List<GenericChangedEntry<ApplicationUser>>
            {
                new(newUser, existentUser.CloneTyped(), EntryState.Modified),
            };

            await _eventPublisher.Publish(new UserChangingEvent(changedEntries));

            //We need to use Patch method to update already tracked by DbContent entity, unless the UpdateAsync for passed user will throw exception
            //"The instance of entity type 'ApplicationUser' cannot be tracked because another instance with the same key value for {'Id'} is already being tracked. When attaching existing entities, ensure that only one entity instance with a given key value is attached"
            newUser.Patch(existentUser);

            var result = await base.UpdateUserAsync(existentUser);

            if (result.Succeeded)
            {
                SecurityCacheRegion.ExpireUser(existentUser);
                var events = changedEntries.GenerateSecurityEventsByChanges();
                var tasks = events.Select(x => _eventPublisher.Publish(x));
                await Task.WhenAll(tasks);
            }

            return result;
        }

        public override async Task<IdentityResult> UpdateAsync(ApplicationUser user)
        {
            var result = await base.UpdateAsync(user);

            if (result.Succeeded)
            {
                await UpdateUserRolesAsync(user);
                await UpdateUserLoginsAsync(user);
            }

            return result;
        }

        protected virtual async Task UpdateUserRolesAsync(ApplicationUser user)
        {
            if (user.Roles is null)
            {
                return;
            }

            var targetRoles = await GetRolesAsync(user);
            var sourceRoles = user.Roles.Select(x => x.Name).ToList();

            //Add
            foreach (var newRole in sourceRoles.Except(targetRoles, StringComparer.OrdinalIgnoreCase))
            {
                await AddToRoleAsync(user, newRole);
            }

            //Remove
            foreach (var removeRole in targetRoles.Except(sourceRoles, StringComparer.OrdinalIgnoreCase))
            {
                await RemoveFromRoleAsync(user, removeRole);
            }
        }

        protected virtual async Task UpdateUserLoginsAsync(ApplicationUser user)
        {
            if (user.Logins is null)
            {
                return;
            }

            var targetLogins = await GetLoginsAsync(user);
            var sourceLogins = user.Logins.Select(x => new UserLoginInfo(x.LoginProvider, x.ProviderKey, null)).ToList();

            foreach (var item in sourceLogins.Where(x => targetLogins.All(y => x.LoginProvider + x.ProviderKey != y.LoginProvider + y.ProviderKey)))
            {
                await AddLoginAsync(user, item);
            }

            foreach (var item in targetLogins.Where(x => sourceLogins.All(y => x.LoginProvider + x.ProviderKey != y.LoginProvider + y.ProviderKey)))
            {
                await RemoveLoginAsync(user, item.LoginProvider, item.ProviderKey);
            }
        }

        public override async Task<IdentityResult> CreateAsync(ApplicationUser user)
        {
            ArgumentNullException.ThrowIfNull(user);

            // Role memberships are added from Roles only (below). UserRoles is the EF navigation behind them:
            // it is not taken from the incoming object.
            user.UserRoles = null;

            var changedEntries = new List<GenericChangedEntry<ApplicationUser>>
            {
                new(user, EntryState.Added),
            };
            await _eventPublisher.Publish(new UserChangingEvent(changedEntries));

            var result = await base.CreateAsync(user);
            if (result.Succeeded)
            {
                if (user.Roles?.Count > 0)
                {
                    //Add
                    foreach (var newRole in user.Roles)
                    {
                        await AddToRoleAsync(user, newRole.Name);
                    }
                }

                // add external logins
                if (user.Logins?.Length > 0)
                {
                    foreach (var login in user.Logins)
                    {
                        await AddLoginAsync(user, new UserLoginInfo(login.LoginProvider, login.ProviderKey, null));
                    }
                }

                SecurityCacheRegion.ExpireUser(user);
                await _eventPublisher.Publish(new UserChangedEvent(changedEntries));
            }

            return result;
        }

        public override async Task<IdentityResult> CreateAsync(ApplicationUser user, string password)
        {
            // A new account has no settings of its own: the defaults of its account type decide whether it may have a password
            if (!await IsPasswordSignInAllowedAsync(user))
            {
                return IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled());
            }

            var result = await base.CreateAsync(user, password);

            if (result.Succeeded)
            {
                await SavePasswordHistory(user, password);
            }

            return result;
        }

        public override async Task<IdentityResult> AddToRoleAsync(ApplicationUser user, string role)
        {
            var result = await base.AddToRoleAsync(user, role);
            if (result.Succeeded)
            {
                await _eventPublisher.Publish(new UserRoleAddedEvent(user, role));
            }

            return result;
        }

        public override async Task<IdentityResult> RemoveFromRoleAsync(ApplicationUser user, string role)
        {
            var result = await base.RemoveFromRoleAsync(user, role);
            if (result.Succeeded)
            {
                await _eventPublisher.Publish(new UserRoleRemovedEvent(user, role));
            }

            return result;
        }


        /// <summary>
        /// Load detailed user information: Roles, external logins, claims (permissions)
        /// </summary>
        /// <param name="user"></param>
        /// <returns></returns>
        protected virtual async Task LoadUserDetailsAsync(ApplicationUser user)
        {
            ArgumentNullException.ThrowIfNull(user);

            // check password expiry policy and mark password as expired, if needed
            var lastPasswordChangeDate = user.LastPasswordChangedDate ?? user.CreatedDate;
            if (!user.PasswordExpired &&
                _userOptionsExtended.MaxPasswordAge != null &&
                _userOptionsExtended.MaxPasswordAge.Value > TimeSpan.Zero &&
                lastPasswordChangeDate.Add(_userOptionsExtended.MaxPasswordAge.Value) < DateTime.UtcNow)
            {
                user.PasswordExpired = true;
            }

            user.Roles = new List<Role>();
            foreach (var roleName in await base.GetRolesAsync(user))
            {
                var role = await _roleManager.FindByNameAsync(roleName);
                if (role is not null)
                {
                    user.Roles.Add(role);
                }
            }

            // Read associated logins
            var logins = await base.GetLoginsAsync(user);
            user.Logins = logins.Select(x => new ApplicationUserLogin { LoginProvider = x.LoginProvider, ProviderKey = x.ProviderKey }).ToArray();
        }

        /// <summary>
        /// Finds existing user and loads its details
        /// </summary>
        /// <param name="user"></param>
        /// <returns>Returns null, if no user found, otherwise user with details.</returns>
        protected virtual async Task<ApplicationUser> LoadExistingUser(ApplicationUser user)
        {
            var result = await LoadExistingUserById(user);

            if (result is null)
            {
                //It is important to call base.FindByNameAsync method to avoid of update a cached user.
                result = await base.FindByNameAsync(user.UserName);

                if (result is not null)
                {
                    await LoadUserDetailsAsync(result);
                }
            }

            return result;
        }

        /// <summary>
        /// Finds existing user by its id alone and loads its details
        /// </summary>
        /// <param name="user"></param>
        /// <returns>Returns null, if no user found, otherwise user with details.</returns>
        protected virtual async Task<ApplicationUser> LoadExistingUserById(ApplicationUser user)
        {
            ApplicationUser result = null;

            if (!string.IsNullOrEmpty(user.Id))
            {
                //It is important to call base.FindByIdAsync method to avoid of update a cached user.
                result = await base.FindByIdAsync(user.Id);
            }

            if (result is not null)
            {
                await LoadUserDetailsAsync(result);
            }

            return result;
        }
    }
}
