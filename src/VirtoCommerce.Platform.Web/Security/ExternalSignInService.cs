using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Authentication;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.ExternalSignIn;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Security.SignInMethods;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Security
{
    public class ExternalSignInService : IExternalSignInService
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly IEventPublisher _eventPublisher;
        private readonly IdentityOptions _identityOptions;
        private readonly ISettingsManager _settingsManager;
        private readonly IEnumerable<ExternalSignInProviderConfiguration> _externalSigninProviderConfigs;
        private readonly IEnumerable<IExternalSignInUserBuilder> _userBuilders;

        public ExternalSignInService(
            SignInManager<ApplicationUser> signInManager,
            IEventPublisher eventPublisher,
            IOptions<IdentityOptions> identityOptions,
            ISettingsManager settingsManager,
            IEnumerable<ExternalSignInProviderConfiguration> externalSigninProviderConfigs,
            IEnumerable<IExternalSignInUserBuilder> userBuilders)
        {
            _signInManager = signInManager;
            _userManager = signInManager.UserManager;
            _eventPublisher = eventPublisher;
            _identityOptions = identityOptions.Value;
            _settingsManager = settingsManager;
            _externalSigninProviderConfigs = externalSigninProviderConfigs;
            _userBuilders = userBuilders;
        }

        public virtual async Task<ExternalSignInResult> SignInAsync()
        {
            var externalLoginInfo = await _signInManager.GetExternalLoginInfoAsync();
            if (externalLoginInfo is null)
            {
                return ExternalSignInResult.Fail();
            }

            // No audit publish here: TryGetUserInfo throws rather than returning false, so this branch
            // is unreachable. Left as-is - changing that is authentication logic, which is out of scope.
            if (!TryGetUserInfo(externalLoginInfo, out var userName, out var userEmail))
            {
                return ExternalSignInResult.Fail();
            }

            var (platformUser, creationDenialReason) = await GetOrCreatePlatformUser(externalLoginInfo, userName, userEmail);
            if (platformUser == null && creationDenialReason != null)
            {
                // No account is created for which the provider would be disabled by default: it could never sign in
                await PublishSignInAttempt(userName, user: null, externalLoginInfo.LoginProvider, succeeded: false, creationDenialReason);
                return ExternalSignInResult.Fail();
            }

            if (platformUser == null)
            {
                // Every exit from here throws, and an attempt that ends in an exception is still an
                // attempt: without these publishes the log would show external sign-ins as either
                // successful or locked out and nothing else.
                await PublishSignInAttempt(userName, user: null, externalLoginInfo.LoginProvider, succeeded: false, SignInFailureReason.UserNotFound);
                throw new AuthenticationException($"The user {externalLoginInfo.Principal.Identity?.Name} for the external provider {externalLoginInfo.ProviderDisplayName} is not found.");
            }

            // The provider can be disabled for the user: the sign-in fails as for a locked out account, back to the sign-in page
            var denialReason = await GetSignInMethodDenialReasonAsync(platformUser, externalLoginInfo.LoginProvider);
            if (denialReason != null)
            {
                await PublishSignInAttempt(userName, platformUser, externalLoginInfo.LoginProvider, succeeded: false, denialReason);
                return ExternalSignInResult.Fail();
            }

            await _eventPublisher.Publish(new BeforeUserLoginEvent(platformUser, externalLoginInfo));

            var externalLoginResult = await _signInManager.ExternalLoginSignInAsync(externalLoginInfo.LoginProvider, externalLoginInfo.ProviderKey, isPersistent: false, bypassTwoFactor: true);

            if (externalLoginResult == SignInResult.Failed)
            {
                await PublishSignInAttempt(userName, platformUser, externalLoginInfo.LoginProvider, succeeded: false, SignInFailureReason.NotAllowed);
                throw new AuthenticationException($"The requested provider {externalLoginInfo.ProviderDisplayName} has not been linked to an account, the provider must be linked from the back office.");
            }

            if (externalLoginResult == SignInResult.LockedOut)
            {
                await PublishSignInAttempt(userName, platformUser, externalLoginInfo.LoginProvider, succeeded: false, SignInFailureReason.LockedOut);
                return ExternalSignInResult.Fail();
            }

            await SetLastLoginDate(platformUser);
            await _eventPublisher.Publish(new UserLoginEvent(platformUser, externalLoginInfo));
            await PublishSignInAttempt(platformUser.UserName, platformUser, externalLoginInfo.LoginProvider, succeeded: true, failureReason: null);

            return ExternalSignInResult.Succeed(externalLoginInfo.LoginProvider, platformUser);
        }

        private Task PublishSignInAttempt(
            string userName,
            ApplicationUser user,
            string provider,
            bool succeeded,
            string failureReason)
        {
            return _eventPublisher.Publish(new UserSignInAttemptEvent
            {
                UserName = userName ?? user?.UserName,
                UserId = user?.Id,
                Succeeded = succeeded,
                FailureReason = failureReason,
                SignInType = SignInType.External,
                Provider = provider,
                StoreId = user?.StoreId,
                MemberId = user?.MemberId,
            });
        }

        private Task<IdentityResult> SetLastLoginDate(ApplicationUser user)
        {
            user.LastLoginDate = DateTime.UtcNow;
            return _userManager.UpdateAsync(user);
        }

        private async Task<(ApplicationUser User, string CreationDenialReason)> GetOrCreatePlatformUser(ExternalLoginInfo externalLoginInfo, string userName, string userEmail)
        {
            var user = await _userManager.FindByLoginAsync(externalLoginInfo.LoginProvider, externalLoginInfo.ProviderKey);

            if (user != null)
            {
                return (user, null);
            }

            user = await _userManager.FindByNameAsync(userName);

            if (user == null && _identityOptions.User.RequireUniqueEmail && !string.IsNullOrEmpty(userEmail))
            {
                user = await _userManager.FindByEmailAsync(userEmail);
            }

            if (user == null && AllowCreateNewUser(externalLoginInfo))
            {
                // Checked before anything is saved: the account type, and the user builders, some of which save data of
                // their own (a contact). A builder may still change the account type, so it is checked again after them.
                var newUser = await BuildNewUserAsync(externalLoginInfo, userName, userEmail);
                if (!IsSignInMethodActiveByDefault(newUser, externalLoginInfo.LoginProvider))
                {
                    return (null, SignInFailureReason.SignInMethodDisabledByDefault);
                }

                await RunUserBuildersAsync(newUser, externalLoginInfo);
                if (!IsSignInMethodActiveByDefault(newUser, externalLoginInfo.LoginProvider))
                {
                    return (null, SignInFailureReason.SignInMethodDisabledByDefault);
                }

                user = await CreateNewUserAsync(newUser, externalLoginInfo);
            }

            // A login is not linked to an account for which the provider is disabled: the sign-in is refused instead
            if (user != null && await IsSignInMethodAllowedAsync(user, externalLoginInfo.LoginProvider))
            {
                var newExternalLogin = new UserLoginInfo(externalLoginInfo.LoginProvider, externalLoginInfo.ProviderKey, externalLoginInfo.ProviderDisplayName);
                await _userManager.AddLoginAsync(user, newExternalLogin);

                // The instance in hand predates the new login, and the user is saved again later in the sign-in
                // (last login date). Saving it as is would remove the login just added, which also changes the
                // security stamp and so invalidates the cookie this sign-in issues. Reload it to pick the login up.
                user = await _userManager.FindByIdAsync(user.Id);
            }

            return (user, null);
        }

        /// <summary>
        /// An account the provider creates for an employee signs in with the provider only: its Password method is disabled.
        /// Customer accounts keep the Password method, the storefront lets them set a password later. When the defaults of
        /// the account type already disable the method, the account keeps the default and gets no setting of its own.
        /// </summary>
        protected virtual async Task DisablePasswordSignInAsync(ApplicationUser user)
        {
            if (user.UserType.EqualsIgnoreCase(nameof(UserType.Customer)) || string.IsNullOrEmpty(user.UserType))
            {
                return;
            }

            var services = GetRequestServices();
            var userAuthenticationService = services?.GetService<IUserAuthenticationService>();
            if (userAuthenticationService == null)
            {
                return;
            }

            var passwordLoginOptions = services.GetService<IOptions<PasswordLoginOptions>>()?.Value ?? new PasswordLoginOptions();
            if (!IsSignInMethodActiveByDefault(user, passwordLoginOptions.AuthenticationType))
            {
                return;
            }

            var scheme = AbstractTypeFactory<UserAuthenticationScheme>.TryCreateInstance();
            scheme.Name = passwordLoginOptions.AuthenticationType;
            scheme.IsActive = false;

            await userAuthenticationService.SaveUserSchemesAsync(user.Id, [scheme]);
        }

        protected virtual Task<bool> IsSignInMethodAllowedAsync(ApplicationUser user, string signInMethodName)
        {
            return GetRequestServices().IsSignInMethodAllowedAsync(user, signInMethodName);
        }

        /// <summary>
        /// Whether the method is enabled for the user by the defaults of its account type. Checked for an account the
        /// provider is about to create, which has no settings of its own yet.
        /// </summary>
        protected virtual bool IsSignInMethodActiveByDefault(ApplicationUser user, string signInMethodName)
        {
            return GetRequestServices().IsSignInMethodActiveByDefault(user, signInMethodName);
        }

        protected virtual Task<string> GetSignInMethodDenialReasonAsync(ApplicationUser user, string signInMethodName)
        {
            return GetRequestServices().GetSignInMethodDenialReasonAsync(user, signInMethodName);
        }

        protected virtual IServiceProvider GetRequestServices()
        {
            try
            {
                return _signInManager.Context?.RequestServices;
            }
            catch (InvalidOperationException)
            {
                // No HTTP context
                return null;
            }
        }

        private bool AllowCreateNewUser(ExternalLoginInfo externalLoginInfo)
        {
            var providerConfig = GetExternalSigninProviderConfiguration(externalLoginInfo);
            return providerConfig?.Provider.AllowCreateNewUser == true;
        }

        private async Task<ApplicationUser> BuildNewUserAsync(ExternalLoginInfo externalLoginInfo, string userName, string userEmail)
        {
            var user = AbstractTypeFactory<ApplicationUser>.TryCreateInstance();

            user.UserName = userName;
            user.Email = userEmail;
            user.EmailConfirmed = true;
            user.UserType = GetDefaultUserType(externalLoginInfo);
            user.StoreId = externalLoginInfo.AuthenticationProperties.GetStoreId();
            user.Status = await _settingsManager.GetValueAsync<string>(PlatformConstants.Settings.Security.DefaultExternalAccountStatus);

            return user;
        }

        private async Task RunUserBuildersAsync(ApplicationUser user, ExternalLoginInfo externalLoginInfo)
        {
            foreach (var userBuilder in _userBuilders)
            {
                await userBuilder.BuildNewUser(user, externalLoginInfo);
            }
        }

        private async Task<ApplicationUser> CreateNewUserAsync(ApplicationUser user, ExternalLoginInfo externalLoginInfo)
        {
            await AddAccountTypeAsync(user.UserType);

            var createResult = await _userManager.CreateAsync(user);
            if (!createResult.Succeeded)
            {
                var joinedErrors = string.Join(Environment.NewLine, createResult.Errors.Select(x => x.Description));
                throw new InvalidOperationException("Failed to save a VC platform account due the errors: " + joinedErrors);
            }

            await DisablePasswordSignInAsync(user);

            var roles = GetDefaultUserRoles(externalLoginInfo);

            if (roles is { Length: > 0 })
            {
                await _userManager.AddToRolesAsync(user, roles);
            }

            return user;
        }

        private string GetDefaultUserType(ExternalLoginInfo externalLoginInfo)
        {
            var userType = externalLoginInfo.AuthenticationProperties?.GetNewUserType();

            if (string.IsNullOrEmpty(userType))
            {
                var providerConfig = GetExternalSigninProviderConfiguration(externalLoginInfo);

                userType = providerConfig?.Provider is not null
                    ? providerConfig.Provider.GetUserType()
                    : "Manager";
            }

            return userType;
        }

        /// <summary>
        /// Adds the account type of an account about to be created to the account types setting, if it is not there.
        /// </summary>
        private async Task AddAccountTypeAsync(string userType)
        {
            if (string.IsNullOrEmpty(userType))
            {
                return;
            }

            var userTypesSetting = await _settingsManager.GetObjectSettingAsync(PlatformConstants.Settings.Security.SecurityAccountTypes.Name);
            var userTypes = userTypesSetting.AllowedValues.Select(x => x.ToString()).ToList();

            if (!userTypes.Contains(userType))
            {
                userTypes.Add(userType);
                userTypesSetting.AllowedValues = userTypes.Select(x => (object)x).ToArray();

                using (await AsyncLock.GetLockByKey("settings").LockAsync())
                {
                    await _settingsManager.SaveObjectSettingsAsync([userTypesSetting]);
                }
            }
        }

        private string[] GetDefaultUserRoles(ExternalLoginInfo externalLoginInfo)
        {
            var userRoles = Array.Empty<string>();
            var providerConfig = GetExternalSigninProviderConfiguration(externalLoginInfo);
            if (providerConfig?.Provider is not null)
            {
                userRoles = providerConfig.Provider.GetUserRoles();
            }

            // Role names are case-insensitive: "Operator" and "operator" are one role, and adding it twice fails
            return userRoles?.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private bool TryGetUserInfo(ExternalLoginInfo externalLoginInfo, out string userName, out string userEmail)
        {
            userName = string.Empty;
            userEmail = string.Empty;

            var providerConfig = GetExternalSigninProviderConfiguration(externalLoginInfo);
            var provider = providerConfig?.Provider;

            if (provider is not null)
            {
                userName = provider.GetUserName(externalLoginInfo);

                userEmail = provider.GetEmail(externalLoginInfo) ??
                            (userName.IsValidEmail() ? userName : null);
            }

            if (string.IsNullOrWhiteSpace(userName))
            {
                throw new InvalidOperationException("External login provider does not return user name.");
            }

            return true;
        }

        private ExternalSignInProviderConfiguration GetExternalSigninProviderConfiguration(ExternalLoginInfo externalLoginInfo)
        {
            return _externalSigninProviderConfigs.FirstOrDefault(x => x.AuthenticationType.EqualsIgnoreCase(externalLoginInfo.LoginProvider));
        }
    }
}
