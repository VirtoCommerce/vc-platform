using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Extensions;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Infrastructure;
using VirtoCommerce.Platform.Modules;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Exceptions;
using VirtoCommerce.Platform.Security.Extensions;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Security.Services;
using VirtoCommerce.Platform.Security.SignInMethods;
using VirtoCommerce.Platform.Web.Model.Security;
using VirtoCommerce.Platform.Web.Security;
using static OpenIddict.Abstractions.OpenIddictConstants;
using PlatformPermissions = VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Controllers.Api
{
    [Route("api/platform/security")]
    public class SecurityController : Controller
    {
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<Role> _roleManager;
        private readonly Core.Security.AuthorizationOptions _securityOptions;
        private readonly UserOptionsExtended _userOptionsExtended;
        private readonly PasswordOptionsExtended _passwordOptions;
        private readonly PasswordLoginOptions _passwordLoginOptions;
        private readonly IdentityOptions _identityOptions;
        private readonly IPermissionsRegistrar _permissionsProvider;
        private readonly IUserSearchService _userSearchService;
        private readonly IRoleSearchService _roleSearchService;
        private readonly IEventPublisher _eventPublisher;
        private readonly IUserApiKeyService _userApiKeyService;
        private readonly ILogger<SecurityController> _logger;
        private readonly IEnumerable<ExternalSignInProviderConfiguration> _externalSigninProviderConfigs;
        private readonly IUserSessionsSearchService _userSessionsSearchService;
        private readonly IUserSessionsService _userSessionsService;
        private readonly IUserLockoutService _userLockoutService;
        private readonly IUserSignInLogSearchService _userSignInLogSearchService;
        private readonly IAdminUIAccessPolicy _adminUIAccessPolicy;
        private readonly IAdminUIAppService _adminUIAppService;
        private readonly ITwoFactorSignInService _twoFactorSignInService;
        private readonly ISignInMethodService _signInMethodService;
        private readonly IUserSecurityChangeAuthorizer _userSecurityChangeAuthorizer;
        private readonly IUserAccountManagementAuthorizer _userAccountManagementAuthorizer;
        private readonly ISettingsManager _settingsManager;
        private readonly ILocalizableSettingService _localizableSettingService;
        private readonly IAuthorizationService _authorizationService;
        private readonly IUserAuthenticationService _userAuthenticationService;
        private readonly IUserSignInMethodsAuthorizer _userSignInMethodsAuthorizer;
        private readonly IUserSignInMethodValidator _userSignInMethodValidator;

        // UserManager.GetChangeEmailTokenPurpose: "ChangeEmail:" and the new address
        private const string ChangeEmailTokenPurposePrefix = "ChangeEmail:";

        public SecurityController(
            SignInManager<ApplicationUser> signInManager,
            RoleManager<Role> roleManager,
            IPermissionsRegistrar permissionsProvider,
            IUserSearchService userSearchService,
            IRoleSearchService roleSearchService,
            IOptions<Core.Security.AuthorizationOptions> securityOptions,
            IOptions<UserOptionsExtended> userOptionsExtended,
            IOptions<PasswordOptionsExtended> passwordOptions,
            IOptions<PasswordLoginOptions> passwordLoginOptions,
            IOptions<IdentityOptions> identityOptions,
            IEventPublisher eventPublisher,
            IUserApiKeyService userApiKeyService,
            ILogger<SecurityController> logger,
            IEnumerable<ExternalSignInProviderConfiguration> externalSigninProviderConfigs,
            IUserSessionsSearchService userSessionsSearchService,
            IUserSessionsService userSessionsService,
            IAdminUIAccessPolicy adminUIAccessPolicy,
            IUserSignInLogSearchService userSignInLogSearchService,
            ITwoFactorSignInService twoFactorSignInService,
            ISignInMethodService signInMethodService,
            IAdminUIAppService adminUIAppService,
            IUserSecurityChangeAuthorizer userSecurityChangeAuthorizer,
            IUserAccountManagementAuthorizer userAccountManagementAuthorizer,
            IAuthorizationService authorizationService,
            ISettingsManager settingsManager,
            ILocalizableSettingService localizableSettingService,
            IUserLockoutService userLockoutService,
            IUserAuthenticationService userAuthenticationService,
            IUserSignInMethodsAuthorizer userSignInMethodsAuthorizer,
            IUserSignInMethodValidator userSignInMethodValidator)
        {
            _userLockoutService = userLockoutService;
            _userAuthenticationService = userAuthenticationService;
            _userSignInMethodsAuthorizer = userSignInMethodsAuthorizer;
            _userSignInMethodValidator = userSignInMethodValidator;
            _adminUIAppService = adminUIAppService;
            _userSecurityChangeAuthorizer = userSecurityChangeAuthorizer;
            _userAccountManagementAuthorizer = userAccountManagementAuthorizer;
            _settingsManager = settingsManager;
            _localizableSettingService = localizableSettingService;
            _authorizationService = authorizationService;
            _signInManager = signInManager;
            _securityOptions = securityOptions.Value;
            _userOptionsExtended = userOptionsExtended.Value;
            _passwordOptions = passwordOptions.Value;
            _passwordLoginOptions = passwordLoginOptions.Value ?? new PasswordLoginOptions();
            _identityOptions = identityOptions.Value;
            _permissionsProvider = permissionsProvider;
            _roleManager = roleManager;
            _userSearchService = userSearchService;
            _roleSearchService = roleSearchService;
            _eventPublisher = eventPublisher;
            _userApiKeyService = userApiKeyService;
            _logger = logger;
            _externalSigninProviderConfigs = externalSigninProviderConfigs;
            _userSessionsSearchService = userSessionsSearchService;
            _userSessionsService = userSessionsService;
            _adminUIAccessPolicy = adminUIAccessPolicy;
            _userSignInLogSearchService = userSignInLogSearchService;
            _twoFactorSignInService = twoFactorSignInService;
            _signInMethodService = signInMethodService;
        }

        private UserManager<ApplicationUser> UserManager => _signInManager.UserManager;

        private const int MaxSignInLogPageSize = 10000;

        /// <summary>
        /// The shortest key a client may choose. A UUID, which older admin UIs generate, is 36 characters; keys the
        /// platform generates are 46.
        /// </summary>
        private const int MinimumClientApiKeyLength = 32;

        /// <summary>
        /// The longest key a client may choose: the column that held keys before key hashing.
        /// </summary>
        private const int MaximumClientApiKeyLength = 128;

        /// <summary>
        /// Visible ASCII only, the characters an HTTP header carries unchanged: no spaces, no control characters.
        /// </summary>
        private static readonly Regex _clientApiKeyPattern = new(@"^[!-~]+$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

        [HttpPost]
        [Route("users/{userId}/sessions/search")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserSessionSearchResult>> SearchUserSessions([FromRoute] string userId, [FromBody] UserSessionSearchCriteria criteria)
        {
            criteria.UserId = userId;
            var result = await _userSessionsSearchService.SearchAsync(criteria);
            return Ok(result);
        }

        [HttpDelete]
        [Route("users/{userId}/sessions/{id}")]
        [Authorize(PlatformPermissions.SecurityRevokeToken)]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        public async Task<ActionResult> TerminateUserSession([FromRoute] string userId, [FromRoute] string id)
        {
            if (await RefuseUserManagementAsync(await UserManager.FindByIdAsync(userId)) is { } refusal)
            {
                return refusal;
            }

            // The check above is about userId only: the session must also belong to that user
            var sessions = await _userSessionsSearchService.SearchAsync(new UserSessionSearchCriteria { UserId = userId, ObjectIds = [id], Take = 1 });
            if (sessions?.Results?.Any(x => x.Id == id) != true)
            {
                return NotFound();
            }

            await _userSessionsService.TerminateUserSession(id);
            return NoContent();
        }

        [HttpDelete]
        [Route("users/{userId}/sessions")]
        [Authorize(PlatformPermissions.SecurityRevokeToken)]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        public async Task<ActionResult> TerminateAllUserSessions([FromRoute] string userId)
        {
            if (await RefuseUserManagementAsync(await UserManager.FindByIdAsync(userId)) is { } refusal)
            {
                return refusal;
            }

            await _userSessionsService.TerminateAllUserSessions(userId);
            return NoContent();
        }

        /// <summary>
        /// Search the sign-in audit log: every sign-in attempt, successful or failed, including login-on-behalf.
        /// </summary>
        [HttpPost]
        [Route("sign-in-log/search")]
        [Authorize(PlatformPermissions.SecuritySignInLogRead)]
        public async Task<ActionResult<UserSignInLogSearchResult>> SearchSignInLog([FromBody] UserSignInLogSearchCriteria criteria)
        {
            // The log is sized in millions of rows, so an unbounded page size is a memory hazard
            // even for a caller who holds the permission.
            criteria.Take = Math.Clamp(criteria.Take, 0, MaxSignInLogPageSize);

            var result = await _userSignInLogSearchService.SearchAsync(criteria);
            return Ok(result);
        }

        /// <summary>
        /// Aggregates over the sign-in audit log for the given criteria.
        /// </summary>
        [HttpPost]
        [Route("sign-in-log/stats")]
        [Authorize(PlatformPermissions.SecuritySignInLogRead)]
        public async Task<ActionResult<UserSignInLogStats>> GetSignInLogStats([FromBody] UserSignInLogSearchCriteria criteria)
        {
            var result = await _userSignInLogSearchService.GetStats(criteria);
            return Ok(result);
        }

        /// <summary>
        /// Sign in with user name and password
        /// </summary>
        /// <remarks>
        /// Verifies provided credentials and if succeeded returns full user details, otherwise returns 401 Unauthorized.
        /// </remarks>
        /// <param name="request">Login request.</param>
        [HttpPost]
        [Route("login")]
        [AllowAnonymous]
        [CaptchaProtected(CaptchaConstants.Operations.BackOfficeSignIn, SubjectParameter = "request.UserName")]
        public async Task<ActionResult<SignInResult>> Login([FromBody] LoginRequest request)
        {
            if (request?.UserName == null || request.Password == null)
            {
                return BadRequest();
            }

            // Measure the duration of a succeeded response and delay subsequent failed responses to prevent timing attacks
            var delayedResponse = DelayedResponse.Create(nameof(SecurityController), nameof(Login));

            var user = await UserManager.FindByNameAsync(request.UserName);

            // Allows signin to back office by either username (login) or email if IdentityOptions.User.RequireUniqueEmail is True.
            if (user == null && _identityOptions.User.RequireUniqueEmail)
            {
                try
                {
                    user = await UserManager.FindByEmailAsync(request.UserName);
                }
                catch (DuplicateEmailException)
                {
                    await PublishSignInAttempt(request.UserName, user: null, succeeded: false, SignInFailureReason.DuplicateEmail);
                    await delayedResponse.FailAsync();
                    return Ok(SignInResult.Failed);
                }
            }

            if (user == null)
            {
                await PublishSignInAttempt(request.UserName, user: null, succeeded: false, SignInFailureReason.UserNotFound);
                await delayedResponse.FailAsync();
                return Ok(SignInResult.Failed);
            }

            var passwordDenialReason = await _userSignInMethodValidator.GetDenialReasonAsync(user, _passwordLoginOptions.AuthenticationType);
            if (passwordDenialReason != null)
            {
                await PublishSignInAttempt(request.UserName, user, succeeded: false, passwordDenialReason);
                await delayedResponse.FailAsync();
                return Ok(SignInResult.Failed);
            }

            await _eventPublisher.Publish(new BeforeUserLoginEvent(user));

            var loginResult = await _signInManager.PasswordSignInAsync(user, request.Password, request.RememberMe, lockoutOnFailure: true);

            if (!loginResult.Succeeded)
            {
                await PublishSignInAttempt(request.UserName, user, succeeded: false, await GetFailureReasonAsync(loginResult));
                await delayedResponse.FailAsync();
                return Ok(loginResult);
            }

            if (await RefuseSignInWithoutSecondFactorAsync(user))
            {
                await PublishSignInAttempt(request.UserName, user, succeeded: false, SignInFailureReason.TwoFactorUnavailable);
                await delayedResponse.FailAsync();
                return Ok(SignInResult.Failed);
            }

            // PasswordSignInAsync takes no authentication method, so the cookie is reissued with it
            await _signInManager.SignInAsync(user, request.RememberMe, SignInType.Password);

            await SetLastLoginDate(user);
            await _eventPublisher.Publish(new UserLoginEvent(user));
            await PublishSignInAttempt(request.UserName, user, succeeded: true, failureReason: null);

            //Do not allow login to admin customers and rejected users
            if (await UserManager.IsInRoleAsync(user, PlatformConstants.Security.SystemRoles.Customer))
            {
                loginResult = SignInResult.NotAllowed;
            }

            await delayedResponse.SucceedAsync();

            return Ok(loginResult);
        }

        /// <summary>
        /// Sign out
        /// </summary>
        [HttpGet]
        [Authorize]
        [AllowAnonymous]
        [Route("logout")]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        public async Task<ActionResult> Logout()
        {
            var user = await GetCurrentUserAsync();
            if (user != null)
            {
                // Rotate the security stamp so any previously issued (and potentially captured)
                // authentication cookie is rejected at the next security-stamp validation.
                // This enforces server-side session revocation on logout.
                await UserManager.UpdateSecurityStampAsync(user);
                await _signInManager.SignOutAsync();
                await _eventPublisher.Publish(new UserLogoutEvent(user));
                await PublishSignInAttempt(user.UserName, user, succeeded: true, failureReason: null, SignInType.Logout);
            }

            return NoContent();
        }

        /// <summary>
        /// Get current user details
        /// </summary>
        [HttpGet]
        [Authorize]
        [AllowAnonymous]
        [Route("currentuser")]
        public async Task<ActionResult<UserDetail>> GetCurrentUser()
        {
            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return Ok(new { });
            }

            var permissions = user.Roles.SelectMany(x => x.Permissions).Select(x => x.Name).Distinct().ToArray();
            var adminUIAccess = await _adminUIAccessPolicy.EvaluateAsync(
                new AdminUIAccessContext { User = user, Permissions = permissions },
                HttpContext.RequestAborted);

            if (!adminUIAccess.IsAllowed)
            {
                _logger.LogInformation("Admin UI access denied for user {user}: {reason}",
                    UserManager.SanitizeUserName(user.UserName), adminUIAccess.DenyReason);
            }

            var result = new UserDetail
            {
                Id = user.Id,
                IsAdministrator = user.IsAdministrator,
                UserName = user.UserName,
                PasswordExpired = user.PasswordExpired,
                DaysTillPasswordExpiry = PasswordExpiryHelper.ContDaysTillPasswordExpiry(user, _userOptionsExtended),
                Permissions = permissions,
                AuthenticationMethod = HttpContext.User.GetAuthenticationMethod(),
                IsPasswordSignIn = HttpContext.User.IsPasswordSignIn(),
                MemberId = user.MemberId,
                CanAccessAdminUI = adminUIAccess.IsAllowed,
            };

            if (!result.IsPasswordSignIn)
            {
                result.PasswordExpired = false;
                result.DaysTillPasswordExpiry = -1;
            }

            return Ok(result);
        }

        [HttpGet]
        [Authorize]
        [Route("userinfo")]
        public async Task<ActionResult<Claim[]>> Userinfo()
        {
            var user = await UserManager.GetUserAsync(User);
            if (user == null)
            {
                return BadRequest(new OpenIddictResponse
                {
                    Error = Errors.InvalidGrant,
                    ErrorDescription = "The user profile is no longer available."
                });
            }

            var claims = new JObject
            {
                //TODO: replace to PrinciplaClaims

                // Note: the "sub" claim is a mandatory claim and must be included in the JSON response.
                [Claims.Subject] = await UserManager.GetUserIdAsync(user)
            };

            if (User.HasClaim(Claims.Scope, Scopes.Email))
            {
                claims[Claims.Email] = await UserManager.GetEmailAsync(user);
                claims[Claims.EmailVerified] = await UserManager.IsEmailConfirmedAsync(user);
            }

            if (User.HasClaim(Claims.Scope, Scopes.Phone))
            {
                claims[Claims.PhoneNumber] = await UserManager.GetPhoneNumberAsync(user);
                claims[Claims.PhoneNumberVerified] = await UserManager.IsPhoneNumberConfirmedAsync(user);
            }

            if (User.HasClaim(Claims.Scope, Scopes.Roles))
            {
                claims["roles"] = JArray.FromObject(await UserManager.GetRolesAsync(user));
            }

            // Note: the complete list of standard claims supported by the OpenID Connect specification
            // can be found here: http://openid.net/specs/openid-connect-core-1_0.html#StandardClaims

            return Json(claims);
        }

        /// <summary>
        /// Get all registered permissions
        /// </summary>
        [HttpGet]
        [Route("permissions")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public ActionResult<Permission[]> GetAllRegisteredPermissions()
        {
            var result = _permissionsProvider.GetAllPermissions().ToArray();
            return Ok(result);
        }

        /// <summary>
        /// SearchAsync roles by keyword
        /// </summary>
        /// <param name="request">SearchAsync parameters.</param>
        [HttpPost]
        [Route("roles/search")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<RoleSearchResult>> SearchRoles([FromBody] RoleSearchCriteria request)
        {
            var result = await _roleSearchService.SearchRolesAsync(request);
            return Ok(result);
        }

        /// <summary>
        /// Get role by ID
        /// </summary>
        /// <param name="roleName"></param>
        [HttpGet]
        [Route("roles/{roleName}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<Role>> GetRole([FromRoute] string roleName)
        {
            var result = await _roleManager.FindByNameAsync(roleName);
            return Ok(result);
        }

        /// <summary>
        /// Delete roles by ID
        /// </summary>
        /// <param name="roleIds">An array of role IDs.</param>
        [HttpDelete]
        [Route("roles")]
        [Authorize]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult> DeleteRoles([FromQuery(Name = "ids")] string[] roleIds)
        {
            if (!await HasPermissionAsync(PlatformPermissions.SecurityRolesDelete))
            {
                return Forbidden($"Deleting roles requires the {PlatformPermissions.SecurityRolesDelete} permission.");
            }

            if (roleIds != null)
            {
                foreach (var roleId in roleIds)
                {
                    var role = await _roleManager.FindByIdAsync(roleId);
                    if (role != null)
                    {
                        await _roleManager.DeleteAsync(role);
                    }
                }
            }

            return NoContent();
        }

        /// <summary>
        /// Update an existing role or create new
        /// </summary>
        /// <param name="role"></param>
        [HttpPut]
        [Route("roles")]
        [Authorize]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<SecurityResult>> UpdateRole([FromBody] Role role)
        {
            // Before anything is looked up, so a caller without either permission cannot tell which roles exist
            if (!await HasPermissionAsync(PlatformPermissions.SecurityRolesCreate) && !await HasPermissionAsync(PlatformPermissions.SecurityRolesUpdate))
            {
                return Forbidden($"Creating or changing a role requires the {PlatformPermissions.SecurityRolesCreate} or {PlatformPermissions.SecurityRolesUpdate} permission.");
            }

            if (PlatformConstants.Security.SystemRoles.IsSystemRole(role.Name))
            {
                return BadRequest(new SecurityResult { Succeeded = false, Errors = [$"The role name '{role.Name}' is reserved."] });
            }

            // The stored role with its permissions, for the permission check below; null for a new role
            Role storedRole = null;
            bool roleExists;
            if (string.IsNullOrEmpty(role.Id))
            {
                roleExists = await _roleManager.RoleExistsAsync(role.Name);
                storedRole = roleExists ? await _roleManager.FindByNameAsync(role.Name) : null;
            }
            else
            {
                storedRole = await _roleManager.FindByIdAsync(role.Id);
                roleExists = storedRole != null;
            }

            var requiredPermission = roleExists ? PlatformPermissions.SecurityRolesUpdate : PlatformPermissions.SecurityRolesCreate;
            if (!await HasPermissionAsync(requiredPermission))
            {
                return Forbidden(roleExists
                    ? $"Changing a role requires the {PlatformPermissions.SecurityRolesUpdate} permission."
                    : $"Creating a role requires the {PlatformPermissions.SecurityRolesCreate} permission.");
            }

            var permissionDenials = _userSecurityChangeAuthorizer.GetRolePermissionsChangeDenialReasons(User, storedRole, role);
            if (permissionDenials.Count > 0)
            {
                return Forbidden(permissionDenials);
            }

            var identityResult = roleExists
                ? await _roleManager.UpdateAsync(role)
                : await _roleManager.CreateAsync(role);

            return Ok(identityResult.ToSecurityResult());
        }

        /// <summary>
        /// SearchAsync users by keyword
        /// </summary>
        /// <param name="criteria">Search criteria.</param>
        [HttpPost]
        [Route("users/search")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserSearchResult>> SearchUsers([FromBody] UserSearchCriteria criteria)
        {
            var result = await _userSearchService.SearchUsersAsync(criteria);

            result.Results = ReduceUsersDetails(result.Results);

            return Ok(result);
        }

        /// <summary>
        /// Get users by IDs
        /// </summary>
        /// <param name="ids">An array of user IDs.</param>
        [HttpGet]
        [Route("users")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<ApplicationUser[]>> GetUsersByIds([FromQuery] string[] ids)
        {
            if (ids.IsNullOrEmpty())
            {
                return Ok(Array.Empty<ApplicationUser>());
            }

            var criteria = AbstractTypeFactory<UserSearchCriteria>.TryCreateInstance();
            criteria.ObjectIds = ids;
            criteria.Take = ids.Length;

            var result = await _userSearchService.SearchUsersAsync(criteria);

            return Ok(ReduceUsersDetails(result.Results));
        }

        /// <summary>
        /// Get user details by user name
        /// </summary>
        /// <param name="userName"></param>
        [HttpGet]
        [Route("users/{userName}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<ApplicationUser>> GetUserByName([FromRoute] string userName)
        {
            var result = await UserManager.FindByNameAsync(userName);

            result = ReduceUserDetails(result);

            return Ok(result);
        }

        /// <summary>
        /// Get user details by user ID
        /// </summary>
        /// <param name="id"></param>
        [HttpGet]
        [Route("users/id/{id}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<ApplicationUser>> GetUserById([FromRoute] string id)
        {
            var result = await UserManager.FindByIdAsync(id);

            result = ReduceUserDetails(result);

            return Ok(result);
        }

        /// <summary>
        /// Get user details by user email
        /// </summary>
        /// <param name="email"></param>
        [HttpGet]
        [Route("users/email/{email}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<ApplicationUser>> GetUserByEmail([FromRoute] string email)
        {
            try
            {
                var result = await UserManager.FindByEmailAsync(email);
                result = ReduceUserDetails(result);
                return Ok(result);
            }
            catch (DuplicateEmailException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        /// <summary>
        /// Get user details by external login provider
        /// </summary>
        [HttpGet]
        [Route("users/login/external/{loginProvider}/{providerKey}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<ApplicationUser>> GetUserByLogin([FromRoute] string loginProvider, [FromRoute] string providerKey)
        {
            var result = await UserManager.FindByLoginAsync(loginProvider, providerKey);

            result = ReduceUserDetails(result);

            return Ok(result);
        }

        /// <summary>
        /// Create new user
        /// </summary>
        [HttpPost]
        [Route("users/create")]
        [Authorize(PlatformPermissions.SecurityCreate)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<SecurityResult>> Create([FromBody] ApplicationUser newUser)
        {
            var defaultAccountType = await _settingsManager.GetValueAsync<string>(PlatformConstants.Settings.Security.DefaultAccountType);
            if (string.IsNullOrEmpty(newUser.UserType))
            {
                newUser.UserType = defaultAccountType;
            }

            var denials = _userSecurityChangeAuthorizer.GetDenialReasons(User, new UserSecurityChange
            {
                IsUserCreation = true,
                NewIsAdministrator = newUser.IsAdministrator,
                NewAccountType = newUser.UserType,
                DefaultAccountType = defaultAccountType,
                AddedRoles = await LoadRolesAsync(newUser.Roles?.Select(x => x?.Name)),
            });

            if (denials.Count > 0)
            {
                return Forbidden(denials);
            }

            // An external login lets whoever owns that identity sign in to the new account
            if (newUser.Logins?.Length > 0 && !User.IsInRole(PlatformConstants.Security.SystemRoles.Administrator))
            {
                return Forbidden("Linking external logins to a new account requires an administrator.");
            }

            // Only a user who may set passwords for the account type may give a new account a password
            var hasPassword = !string.IsNullOrEmpty(newUser.Password);
            if (hasPassword)
            {
                var passwordDenials = _userSignInMethodsAuthorizer.GetDenialReasons(User, PlatformPermissions.SecurityUpdateCredentials, newUser.UserType, newUser.IsAdministrator);
                if (passwordDenials.Count > 0)
                {
                    return Forbidden(["PasswordNotAllowed: setting a password for a new account requires the " + PlatformPermissions.SecurityUpdateCredentials + " permission.", .. passwordDenials]);
                }
            }

            ClearServerOwnedFields(newUser);

            var identityResult = hasPassword
                ? await UserManager.CreateAsync(newUser, newUser.Password)
                : await UserManager.CreateAsync(newUser);

            // An employee or integration account created without a password signs in with SSO or an API key only
            if (identityResult.Succeeded && !hasPassword && !IsCustomerAccountType(newUser.UserType) &&
                _userSignInMethodValidator.IsActiveByDefault(newUser, _passwordLoginOptions.AuthenticationType))
            {
                await SetSignInMethodStatesAsync(newUser.Id, [new UserSignInMethodState { Name = _passwordLoginOptions.AuthenticationType, IsActive = false }]);
            }

            return Ok(identityResult.ToSecurityResult());
        }

        /// <summary>
        /// Change password for current user.
        /// </summary>
        /// <param name="changePassword">Old and new passwords.</param>
        /// <returns>Result of password change</returns>
        [HttpPost]
        [Route("currentuser/changepassword")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [Authorize]
        public async Task<ActionResult<SecurityResult>> ChangeCurrentUserPassword([FromBody] ChangePasswordRequest changePassword)
        {
            if (User.IsImpersonated())
            {
                return Forbid();
            }

            return await ChangeUserPasswordAsync(User.Identity.Name, changePassword, ownNeedsUpdate: false);
        }

        /// <summary>
        /// Change password. Another user's password needs <see cref="PlatformPermissions.SecurityUpdateCredentials"/> for its
        /// account type, the user's own needs <see cref="PlatformPermissions.SecurityUpdate"/>.
        /// </summary>
        /// <param name="userName">user name</param>
        /// <param name="changePassword">Old and new passwords.</param>
        [HttpPost]
        [Route("users/{userName}/changepassword")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public Task<ActionResult<SecurityResult>> ChangePassword([FromRoute] string userName, [FromBody] ChangePasswordRequest changePassword)
        {
            return ChangeUserPasswordAsync(userName, changePassword, ownNeedsUpdate: true);
        }

        /// <summary>
        /// Who may change the password of the user, and whether the user can have it changed: an account locked out cannot.
        /// </summary>
        private async Task<ObjectResult> RefusePasswordChangeAsync(ApplicationUser user, bool ownNeedsUpdate)
        {
            if (await RefuseCredentialsChangeAsync(user) is { } refusal)
            {
                return refusal;
            }

            if (ownNeedsUpdate && await RefuseOwnPasswordWithoutUpdateAsync(user) is { } ownRefusal)
            {
                return ownRefusal;
            }

            return await UserManager.IsLockedOutAsync(user)
                ? BadRequest(new SecurityResult { Errors = ["Your account is locked."] })
                : null;
        }

        private async Task<ActionResult<SecurityResult>> ChangeUserPasswordAsync(string userName, ChangePasswordRequest changePassword, bool ownNeedsUpdate)
        {
            var currentUser = await GetCurrentUserAllowedToSetPasswordsAsync();

            if (!_passwordLoginOptions.Enabled)
            {
                return BadRequest(new SecurityResult { Errors = ["Password login is disabled"] });
            }

            if (changePassword.OldPassword == changePassword.NewPassword)
            {
                return BadRequest(new SecurityResult { Errors = ["You have used this password in the past. Choose another one."] });
            }

            if (!IsUserEditable(userName))
            {
                LogUserForbiddenToEdit(userName);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            var user = await UserManager.FindByNameAsync(userName);
            if (user == null)
            {
                LogUserNotFound(userName);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (await RefusePasswordChangeAsync(user, ownNeedsUpdate) is { } refusal)
            {
                return refusal;
            }

            var hasPassword = await UserManager.HasPasswordAsync(user);
            if (hasPassword && string.IsNullOrEmpty(changePassword.OldPassword))
            {
                return BadRequest(new SecurityResult { Errors = ["Current password is required."] });
            }

            var result = hasPassword
                ? await UserManager.ChangePasswordAsync(user, changePassword.OldPassword, changePassword.NewPassword)
                : await UserManager.AddPasswordAsync(user, changePassword.NewPassword);

            if (result.Succeeded)
            {
                await SetPasswordExpiredAsync(user, MustChangePasswordAtNextSignIn(user, forceChange: false));
                await UserManager.ResetAccessFailedCountAsync(user);
                await TryTerminateUserSessions(currentUser, user);
            }
            else if (!result.Errors.Any(x => x.Code == nameof(SignInMethodErrorDescriber.PasswordSignInDisabled)))
            {
                // Register failed attempt. A refusal for a disabled Password method guesses no password, and counting it would
                // let repeated calls lock the account out, SSO sign-ins too.
                await UserManager.AccessFailedAsync(user);
            }

            return Ok(result.ToSecurityResult());
        }

        /// <summary>
        /// Reset password confirmation. Another user's password needs <see cref="PlatformPermissions.SecurityUpdateCredentials"/>
        /// for its account type, the user's own needs <see cref="PlatformPermissions.SecurityUpdate"/>.
        /// </summary>
        /// <param name="userName"></param>
        /// <param name="request">Password reset information.</param>
        /// <returns>Result of password reset.</returns>
        [HttpPost]
        [Route("users/{userName}/resetpassword")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<SecurityResult>> ResetPassword([FromRoute] string userName, [FromBody] ResetPasswordRequest request)
        {
            var currentUser = await GetCurrentUserAllowedToSetPasswordsAsync();

            if (!_passwordLoginOptions.Enabled)
            {
                return BadRequest(new SecurityResult { Errors = ["Password login is disabled"] });
            }

            var user = await UserManager.FindByNameAsync(userName);
            if (user is null)
            {
                LogUserNotFound(userName);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(userName);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            if (await RefuseCredentialsChangeAsync(user) is { } refusal)
            {
                return refusal;
            }

            if (await RefuseOwnPasswordWithoutUpdateAsync(user) is { } ownRefusal)
            {
                return ownRefusal;
            }

            var result = await SetPasswordAsync(currentUser, user, request.NewPassword, request.ForcePasswordChangeOnNextSignIn);

            return Ok(result.ToSecurityResult());
        }

        /// <summary>
        /// Reset password confirmation
        /// </summary>
        /// <param name="userId"></param>
        /// <param name="request">Password reset information.</param>
        [HttpPost]
        [Route("users/{userId}/resetpasswordconfirm")]
        [AllowAnonymous]
        public async Task<ActionResult<SecurityResult>> ResetPasswordByToken([FromRoute] string userId, [FromBody] ResetPasswordConfirmRequest request)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                LogUserNotFound(userId);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            var result = await UserManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
            if (result.Succeeded && user.PasswordExpired)
            {
                user.PasswordExpired = false;
                await UserManager.UpdateAsync(user);
            }

            if (result.Succeeded)
            {
                // terminate all sessions for password reset requests
                await TryTerminateUserSessions(currentUser: null, sourceUser: user);
            }

            return Ok(result.ToSecurityResult());
        }

        /// <summary>
        /// Validate password reset token
        /// </summary>
        [HttpPost]
        [Route("users/{userId}/validatepasswordresettoken")]
        [AllowAnonymous]
        public async Task<ActionResult<bool>> ValidatePasswordResetToken(string userId, [FromBody] ValidatePasswordResetTokenRequest resetPasswordToken)
        {
            var applicationUser = await UserManager.FindByIdAsync(userId);
            if (applicationUser == null)
            {
                return Ok(false);
            }

            var tokenProvider = UserManager.Options.Tokens.PasswordResetTokenProvider;
            var result = await UserManager.VerifyUserTokenAsync(applicationUser, tokenProvider, "ResetPassword", resetPasswordToken.Token);

            return Ok(result);
        }

        /// <summary>
        /// Send email with instructions on how to reset user password.
        /// </summary>
        /// <remarks>
        /// Verifies provided userName and (if succeeded) sends email.
        /// </remarks>
        [HttpPost]
        [Route("users/{loginOrEmail}/requestpasswordreset")]
        [AllowAnonymous]
        [CaptchaProtected(CaptchaConstants.Operations.RequestPasswordReset, SubjectParameter = "loginOrEmail")]
        public async Task<ActionResult> RequestPasswordReset(string loginOrEmail)
        {
            // Measure the duration of a succeeded response and delay subsequent failed responses to prevent timing attacks
            var delayedResponse = DelayedResponse.Create(nameof(SecurityController), nameof(RequestPasswordReset));

            var user = await UserManager.FindByNameAsync(loginOrEmail);

            if (user == null && _identityOptions.User.RequireUniqueEmail)
            {
                try
                {
                    user = await UserManager.FindByEmailAsync(loginOrEmail);
                }
                catch (DuplicateEmailException)
                {
                    await delayedResponse.FailAsync();
                    return Ok();
                }
            }

            // Return 200 to prevent potential user name/email harvesting
            if (user == null)
            {
                await delayedResponse.FailAsync();
                return Ok();
            }

            var nextRequestDate = user.LastPasswordChangeRequestDate + _passwordOptions.RepeatedResetPasswordTimeLimit;
            if (nextRequestDate != null && nextRequestDate > DateTime.UtcNow)
            {
                await delayedResponse.FailAsync();
                return Ok(new { NextRequestAt = nextRequestDate });
            }

            //Do not permit rejected users and customers
            if (user.Email != null &&
                IsUserEditable(user.UserName) &&
                !IsCustomerAccount(user) &&
                await IsPasswordSignInAllowedAsync(user))
            {
                var token = await UserManager.GeneratePasswordResetTokenAsync(user);

                var callbackUrl = GetPasswordResetCallbackUrl(user, token);

                var requestPasswordResetEvent = new UserRequestPasswordResetEvent(user, callbackUrl);

                await _eventPublisher.Publish(requestPasswordResetEvent);

                user.LastPasswordChangeRequestDate = DateTime.UtcNow;
                await UserManager.UpdateAsync(user);
            }

            await delayedResponse.SucceedAsync();

            return Ok();
        }

        [HttpPost]
        [Route("validatepassword")]
        [AllowAnonymous]
        public async Task<ActionResult<IdentityResult>> ValidatePassword([FromBody] string password)
        {
            var user = await GetCurrentUserAsync();
            var result = await ValidatePassword(user, password);

            return Ok(result);
        }

        [HttpPost]
        [Route("validateuserpassword")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        public async Task<ActionResult<IdentityResult>> ValidateUserPassword([FromBody] ChangePasswordRequest validatePassword)
        {
            if (validatePassword == null)
            {
                throw new ArgumentNullException(nameof(validatePassword));
            }

            if (!validatePassword.UserName.IsNullOrEmpty() && !IsUserEditable(validatePassword.UserName))
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()));
            }

            ApplicationUser user = null;
            if (validatePassword.UserName != null)
            {
                user = await UserManager.FindByNameAsync(validatePassword.UserName);
            }

            var result = await ValidatePassword(user, validatePassword.NewPassword);

            return Ok(result);
        }

        /// <summary>
        /// Update user details by user ID
        /// </summary>
        /// <param name="user">User details.</param>
        [HttpPut]
        [Route("users")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        public async Task<ActionResult<SecurityResult>> Update([FromBody] ApplicationUser user)
        {
            if (user == null)
            {
                throw new ArgumentNullException(nameof(user));
            }

            if (!IsUserEditable(user.UserName))
            {
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            var applicationUser = await UserManager.FindByIdAsync(user.Id);
            if (applicationUser == null)
            {
                LogUserNotFound(user.Id);
                return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            // A request without an account type keeps the stored one
            if (string.IsNullOrEmpty(user.UserType))
            {
                user.UserType = applicationUser.UserType;
            }

            if (await RefuseUserManagementAsync(applicationUser) is { } refusal)
            {
                return refusal;
            }

            var securityChangeDenials = await GetUserUpdateDenialReasonsAsync(applicationUser, user);
            if (securityChangeDenials.Count > 0)
            {
                return Forbidden(securityChangeDenials);
            }

            // A set-password link goes to the email, and an SSO sign-in links an unlinked identity by email: see RefuseEmailChangeAsync
            if (!applicationUser.Email.EqualsIgnoreCase(user.Email) && await RefuseEmailChangeAsync(applicationUser) is { } emailRefusal)
            {
                return emailRefusal;
            }

            if (await RefuseLoginsChangeAsync(applicationUser, user.Logins) is { } loginsRefusal)
            {
                return loginsRefusal;
            }

            // An SSO sign-in links an unlinked external identity to the account with its user name: renaming another
            // user's account is like adding a login to it
            if (!applicationUser.UserName.EqualsIgnoreCase(user.UserName) && await RefuseCredentialsChangeAsync(applicationUser) is { } userNameRefusal)
            {
                return userNameRefusal;
            }

            if (applicationUser.EmailConfirmed != user.EmailConfirmed
                && !Request.HttpContext.User.HasGlobalPermission(PlatformPermissions.SecurityVerifyEmail))
            {
                return Forbid();
            }

            if (!applicationUser.Email.EqualsIgnoreCase(user.Email))
            {
                // SetEmailAsync also: sets EmailConfirmed to false and updates the SecurityStamp
                await UserManager.SetEmailAsync(user, user.Email);
            }

            // Restore PasswordHash and SecurityStamp, use another API for password management
            user.PasswordHash = applicationUser.PasswordHash;
            user.SecurityStamp = applicationUser.SecurityStamp;

            // Legacy storefront scenario: when AllowUpdateProtectedUserFields is enabled,
            // integrations (e.g. vc-storefront) that manage their own ASP.NET Core Identity
            // lockout may push updated lockout/audit state via PUT /users. By default, the
            // protected fields are restored from the database so the API cannot tamper with
            // them as a side effect of profile updates.
            if (!_securityOptions.AllowUpdateProtectedUserFields)
            {
                user.PasswordExpired = applicationUser.PasswordExpired;
                user.LockoutEnabled = applicationUser.LockoutEnabled;
                user.LockoutEnd = applicationUser.LockoutEnd;
                user.LastLoginDate = applicationUser.LastLoginDate;
                user.LastPasswordChangedDate = applicationUser.LastPasswordChangedDate;
                user.LastPasswordChangeRequestDate = applicationUser.LastPasswordChangeRequestDate;
            }

            var result = await UserManager.UpdateAsync(user);

            return Ok(result.ToSecurityResult());
        }

        /// <summary>
        /// Delete users by name
        /// </summary>
        /// <param name="names">An array of user names.</param>
        [HttpDelete]
        [Route("users")]
        [Authorize(PlatformPermissions.SecurityDelete)]
        public async Task<ActionResult> Delete([FromQuery] string[] names)
        {
            if (names == null)
            {
                throw new ArgumentNullException(nameof(names));
            }

            if (names.Any(x => !IsUserEditable(x)))
            {
                return BadRequest(CommonErrorDescriber.UserNotEditable());
            }

            var users = new List<ApplicationUser>();
            foreach (var userName in names)
            {
                var user = await UserManager.FindByNameAsync(userName);
                if (user != null)
                {
                    users.Add(user);
                }
            }

            foreach (var user in users)
            {
                if (await RefuseUserManagementAsync(user) is { } refusal)
                {
                    return refusal;
                }
            }

            foreach (var user in users)
            {
                var result = await UserManager.DeleteAsync(user);
                if (!result.Succeeded)
                {
                    return BadRequest(result);
                }
            }

            return Ok(IdentityResult.Success);
        }

        /// <summary>
        /// Checks if user locked
        /// </summary>
        /// <param name="id">User id</param>
        /// <returns></returns>
        [HttpGet]
        [Route("users/{id}/locked")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserLockedResult>> IsUserLocked([FromRoute] string id)
        {
            var result = new UserLockedResult(false);
            var user = await UserManager.FindByIdAsync(id);
            if (user != null)
            {
                result.Locked = await UserManager.IsLockedOutAsync(user);
            }

            return Ok(result);
        }

        /// <summary>
        /// Checks if manual password change is enabled
        /// </summary>
        [HttpGet]
        [Route("passwordchangeenabled")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserLockedResult>> PasswordChangeEnabled()
        {
            var result = new PasswordChangeEnabledResult(true);

            var currentUser = await GetCurrentUserAsync();
            if (currentUser?.IsAdministrator == true)
            {
                result.Enabled = _passwordOptions.PasswordChangeByAdminEnabled;
            }

            return Ok(result);
        }

        /// <summary>
        /// Lock user
        /// </summary>
        /// <param name="id">>User id</param>
        /// <returns></returns>
        [HttpPost]
        [Route("users/{id}/lock")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        public async Task<ActionResult<SecurityResult>> LockUser([FromRoute] string id)
        {
            var user = await UserManager.FindByIdAsync(id);
            if (user != null)
            {
                if (await RefuseUserManagementAsync(user) is { } refusal)
                {
                    return refusal;
                }

                var result = await _userLockoutService.LockAsync(user);
                return Ok(result.ToSecurityResult());
            }

            return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
        }

        /// <summary>
        /// Unlock user
        /// </summary>
        /// <param name="id">>User id</param>
        /// <returns></returns>
        [HttpPost]
        [Route("users/{id}/unlock")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        public async Task<ActionResult<SecurityResult>> UnlockUser([FromRoute] string id)
        {
            var user = await UserManager.FindByIdAsync(id);
            if (user != null)
            {
                if (await RefuseUserManagementAsync(user) is { } refusal)
                {
                    return refusal;
                }

                var result = await _userLockoutService.UnlockAsync(user);
                return Ok(result.ToSecurityResult());
            }

            return Ok(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
        }

        [HttpGet]
        [Route("users/{id}/apikeys")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserApiKey[]>> GetUserApiKeys([FromRoute] string id)
        {
            var result = await _userApiKeyService.GetAllUserApiKeysAsync(id);
            return Ok(result?.Select(ToApiKeyResponse).ToArray() ?? []);
        }

        /// <summary>
        /// Creates or updates a key. Send no <c>apiKey</c> on a new key to have the platform generate it; the response
        /// is the only place the generated key is ever returned. On an existing key, send no <c>apiKey</c> (or the
        /// hint shown for it) to keep it.
        /// </summary>
        [HttpPost]
        [Route("users/apikeys")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        [ProducesResponseType(typeof(UserApiKey[]), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status400BadRequest, ProblemJsonContentType)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status404NotFound, ProblemJsonContentType)]
        public async Task<ActionResult<UserApiKey[]>> SaveUserApiKey([FromBody] UserApiKey userApiKey)
        {
            if (userApiKey == null)
            {
                return ApiKeyBadRequest("The request has no API key.");
            }

            // No id, or an empty one, is a new key: the platform assigns its id. Any other id must be a stored key's.
            if (userApiKey.Id == string.Empty)
            {
                userApiKey.Id = null;
            }

            UserApiKey storedApiKey = null;
            if (!userApiKey.IsTransient())
            {
                if (!IsValidApiKeyId(userApiKey.Id))
                {
                    return ApiKeyBadRequest($"The API key id must be 1 to {DbContextBase.Length128} characters long and not blank.");
                }

                // A key deleted meanwhile (in another session, say) is not created again under its old id.
                storedApiKey = await _userApiKeyService.GetApiKeyByIdAsync(userApiKey.Id);
                if (storedApiKey == null)
                {
                    return ApiKeyNotFound();
                }

                // An existing key stays with its owner: the body cannot move it to another user.
                if (!string.IsNullOrEmpty(userApiKey.UserId) && userApiKey.UserId != storedApiKey.UserId)
                {
                    return ApiKeyBadRequest("An API key cannot be moved to another user.");
                }

                userApiKey.UserId = storedApiKey.UserId;
            }

            var (owner, denied) = await AuthorizeApiKeyOwnerAsync(userApiKey.UserId, givesSignIn: true);
            if (denied != null)
            {
                return denied;
            }

            userApiKey.UserName = owner.UserName;

            // The hash and hint are the platform's to set. A stored hash is how a backup restore keeps a key, and that
            // goes through the service, not through this endpoint.
            userApiKey.ApiKeyHash = null;
            userApiKey.ApiKeyHint = null;

            // HTTP trims header values, so a key with leading or trailing spaces could never sign in through the
            // api_key header. The value is stored as the client will send it.
            userApiKey.ApiKey = userApiKey.ApiKey?.Trim();

            var validationError = ValidateClientApiKey(userApiKey.ApiKey, storedApiKey);
            if (validationError != null)
            {
                return ApiKeyBadRequest(validationError);
            }

            try
            {
                var result = await _userApiKeyService.SaveApiKeysAsync([userApiKey]);
                return Ok(result.Select(ToApiKeyResponse).ToArray());
            }
            catch (ApiKeyConflictException ex)
            {
                // The same answer as for any other refused value: it says neither whose key this is nor its hash.
                return ApiKeyBadRequest(ex.Message);
            }
        }

        /// <summary>
        /// Checks a key value a client chose. Empty (keep or generate) and the value the client was shown for the
        /// stored key (keep) pass; anything else becomes the key, so it must not look masked and must be long enough.
        /// </summary>
        private static string ValidateClientApiKey(string value, UserApiKey storedApiKey)
        {
            if (string.IsNullOrEmpty(value) ||
                storedApiKey != null && (value == storedApiKey.ApiKeyHint || value == storedApiKey.ApiKey))
            {
                return null;
            }

            if (value.Contains(Sha256ApiKeyHasher.HintSeparator))
            {
                // Saved, the mask would become a real key, readable by everyone who can read the key list.
                return "The API key looks masked. Send an empty value to keep the stored key, or a new key to replace it.";
            }

            if (value.Length < MinimumClientApiKeyLength || value.Length > MaximumClientApiKeyLength)
            {
                return $"The API key must be {MinimumClientApiKeyLength} to {MaximumClientApiKeyLength} characters long. Send an empty value to have the platform generate one.";
            }

            if (!_clientApiKeyPattern.IsMatch(value))
            {
                return "The API key may contain only visible ASCII characters, without spaces. Send an empty value to have the platform generate one.";
            }

            return null;
        }

        /// <summary>
        /// Replaces the key's value with a new generated key, returned in the response and never again.
        /// </summary>
        [HttpPost]
        [Route("users/apikeys/{keyId}/regenerate")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        [ProducesResponseType(typeof(UserApiKey), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status400BadRequest, ProblemJsonContentType)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status404NotFound, ProblemJsonContentType)]
        public async Task<ActionResult<UserApiKey>> RegenerateUserApiKey([FromRoute] string keyId, [FromServices] IApiKeyGenerator apiKeyGenerator)
        {
            // An id no key can have is not looked up.
            var storedApiKey = IsValidApiKeyId(keyId) ? await _userApiKeyService.GetApiKeyByIdAsync(keyId) : null;
            if (storedApiKey == null)
            {
                return ApiKeyNotFound();
            }

            var (_, denied) = await AuthorizeApiKeyOwnerAsync(storedApiKey.UserId, givesSignIn: true);
            if (denied != null)
            {
                return denied;
            }

            var apiKey = AbstractTypeFactory<UserApiKey>.TryCreateInstance();
            apiKey.Id = storedApiKey.Id;
            apiKey.UserId = storedApiKey.UserId;
            apiKey.UserName = storedApiKey.UserName;
            apiKey.IsActive = storedApiKey.IsActive;
            apiKey.ApiKey = apiKeyGenerator.Generate();

            var result = await _userApiKeyService.SaveApiKeysAsync([apiKey]);
            return Ok(ToApiKeyResponse(result[0]));
        }

        [HttpPut]
        [Route("users/apikeys")]
        [Authorize(PlatformPermissions.SecurityUpdate)]
        [ProducesResponseType(typeof(UserApiKey[]), StatusCodes.Status200OK)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status400BadRequest, ProblemJsonContentType)]
        [ProducesResponseType(typeof(ApiKeyProblemDetails), StatusCodes.Status404NotFound, ProblemJsonContentType)]
        public Task<ActionResult<UserApiKey[]>> UpdateUserApiKey([FromBody] UserApiKey userApiKey)
        {
            return SaveUserApiKey(userApiKey);
        }

        /// <summary>
        /// Deletes the keys that exist among <paramref name="ids"/>; unknown ids are skipped. Answers 200 with no body.
        /// </summary>
        [HttpDelete]
        [Route("users/apikeys")]
        [Authorize(PlatformPermissions.SecurityDelete)]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public async Task<ActionResult> DeleteUserApiKeys([FromQuery] string[] ids)
        {
            // An id no key can have is skipped like any unknown id, without a lookup.
            var storedApiKeys = await _userApiKeyService.GetApiKeysByIdsAsync((ids ?? []).Where(IsValidApiKeyId).ToArray());

            foreach (var ownerId in storedApiKeys.Select(x => x.UserId).Distinct())
            {
                var (owner, denied) = await AuthorizeApiKeyOwnerAsync(ownerId);

                // A key whose owner no longer exists cannot sign anyone in; it is deleted without an owner check.
                if (owner != null && denied != null)
                {
                    return denied;
                }
            }

            // Only keys that exist: deleting an unknown id would fail the whole batch in the repository.
            await _userApiKeyService.DeleteApiKeysAsync(storedApiKeys.Select(x => x.Id).ToArray());
            return Ok();
        }

        /// <summary>
        /// Whether the current user may create, change or delete keys of the given user. An administrator's key passes
        /// every permission policy, so only another administrator may manage one; users listed as non-editable are
        /// refused like everywhere else in this controller. A key signs in as its owner: creating, changing or regenerating
        /// another user's key (<paramref name="givesSignIn"/>) also needs <see cref="PlatformPermissions.SecurityUpdateCredentials"/>
        /// for the owner's account type, like setting a password.
        /// </summary>
        private async Task<(ApplicationUser Owner, ActionResult Denied)> AuthorizeApiKeyOwnerAsync(string userId, bool givesSignIn = false)
        {
            var owner = string.IsNullOrEmpty(userId) ? null : await UserManager.FindByIdAsync(userId);
            if (owner == null)
            {
                LogUserNotFound(userId);
                return (null, ApiKeyBadRequest(CommonErrorDescriber.UserNotFound().Description));
            }

            if (!IsUserEditable(owner.UserName))
            {
                LogUserForbiddenToEdit(owner.UserName);
                return (owner, Forbid());
            }

            if ((await GetUserManagementDenialReasonsAsync(owner)).Count > 0)
            {
                _logger.LogWarning("User {CurrentUser} was refused access to the API keys of user {UserId}.",
                    UserManager.SanitizeUserName(User.Identity?.Name), owner.Id);
                return (owner, Forbid());
            }

            if (givesSignIn && await RefuseCredentialsChangeAsync(owner) is { } refusal)
            {
                return (owner, refusal);
            }

            return (owner, null);
        }

        /// <summary>
        /// Whether a key could have this id: the column holds 1 to 128 characters.
        /// </summary>
        private static bool IsValidApiKeyId(string id)
        {
            return !string.IsNullOrWhiteSpace(id) && id.Length <= DbContextBase.Length128;
        }

        /// <summary>
        /// A 400 of the API key endpoints, as RFC 9457 problem details.
        /// </summary>
        private BadRequestObjectResult ApiKeyBadRequest(string detail)
        {
            var result = BadRequest(ApiKeyProblem(StatusCodes.Status400BadRequest, "The API key request is not valid.", detail));
            result.ContentTypes.Add(ProblemJsonContentType);
            return result;
        }

        /// <summary>
        /// A 404 of the API key endpoints, as RFC 9457 problem details. The id sent is not repeated.
        /// </summary>
        private NotFoundObjectResult ApiKeyNotFound()
        {
            var result = NotFound(ApiKeyProblem(StatusCodes.Status404NotFound, "The API key was not found.",
                "The API key was not found. It may have been deleted."));
            result.ContentTypes.Add(ProblemJsonContentType);
            return result;
        }

        private const string ProblemJsonContentType = "application/problem+json";

        /// <summary>
        /// RFC 9457 problem details, with the request path as <c>instance</c> and <c>message</c> repeating <c>detail</c>.
        /// </summary>
        private ApiKeyProblemDetails ApiKeyProblem(int status, string title, string detail)
        {
            return new ApiKeyProblemDetails
            {
                Type = status == StatusCodes.Status404NotFound
                    ? "https://tools.ietf.org/html/rfc9110#section-15.5.5"
                    : "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Title = title,
                Status = status,
                Detail = detail,
                Instance = HttpContext?.Request.Path.Value,
                Message = detail,
            };
        }

        /// <summary>
        /// The account types and statuses users may have, with their names in the given language, and the account types
        /// the current user may create users of. User editors take the lists from here: reading them from settings
        /// needs the settings permissions.
        /// </summary>
        /// <param name="languageCode">The language of the names, for example en-US; without it, the values themselves.</param>
        [HttpGet]
        [Route("accountoptions")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserAccountOptions>> GetUserAccountOptions([FromQuery] string languageCode = null)
        {
            var result = AbstractTypeFactory<UserAccountOptions>.TryCreateInstance();
            result.AccountTypes = await GetSettingValuesAsync(PlatformConstants.Settings.Security.SecurityAccountTypes, languageCode);
            result.DefaultAccountType = await _settingsManager.GetValueAsync<string>(PlatformConstants.Settings.Security.DefaultAccountType);
            result.AccountStatuses = await GetSettingValuesAsync(PlatformConstants.Settings.Security.AccountStatuses, languageCode);
            result.DefaultAccountStatus = await _settingsManager.GetValueAsync<string>(PlatformConstants.Settings.Security.DefaultAccountStatus);

            // Creating a user of this type, without roles, is allowed: Create checks the same before it checks the roles
            result.CreatableAccountTypes = result.AccountTypes
                .Select(x => x.Key)
                .Where(accountType => _userSecurityChangeAuthorizer.GetDenialReasons(User, new UserSecurityChange
                {
                    IsUserCreation = true,
                    NewAccountType = accountType,
                    DefaultAccountType = result.DefaultAccountType,
                }).Count == 0)
                .ToList();

            return Ok(result);
        }

        /// <summary>
        /// Whether the current user may manage the account of a user, and the roles it may assign to that user or remove
        /// from it, as the user's save checks them. Without <paramref name="userId"/>: a new user.
        /// </summary>
        /// <param name="userId">The user; none for a new user.</param>
        /// <param name="accountType">The account type the user is given in the editor; none to keep the stored one (the default
        /// account type for a new user).</param>
        /// <param name="includeRoles">False when only whether the account may be managed is needed, e.g. for a list.</param>
        [HttpGet]
        [Route("usermanagementoptions")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserManagementOptions>> GetUserManagementOptions([FromQuery] string userId = null, [FromQuery] string accountType = null, [FromQuery] bool includeRoles = true)
        {
            ApplicationUser user = null;
            if (!string.IsNullOrEmpty(userId))
            {
                user = await UserManager.FindByIdAsync(userId);
                if (user == null)
                {
                    return NotFound();
                }
            }

            var result = AbstractTypeFactory<UserManagementOptions>.TryCreateInstance();
            result.ManagementDenialReasons = await GetUserManagementDenialReasonsAsync(user);
            result.CanManage = result.ManagementDenialReasons.Count == 0;
            if (!includeRoles)
            {
                return Ok(result);
            }

            if (user == null && string.IsNullOrEmpty(accountType))
            {
                // Create gives a user without an account type the default one
                accountType = await _settingsManager.GetValueAsync<string>(PlatformConstants.Settings.Security.DefaultAccountType);
            }

            var newAccountType = string.IsNullOrEmpty(accountType) ? user?.UserType : accountType;
            var storedAccountType = user == null ? newAccountType : user.UserType;
            // Role search returns roles without their permissions: the scopes are checked on those first, and only the roles
            // they allow are loaded with their permissions for the full check
            var roleNamesInScope = (await _roleSearchService.SearchRolesAsync(new RoleSearchCriteria { Take = int.MaxValue })).Results
                .Where(role => _userSecurityChangeAuthorizer.GetRoleDenialReasons(User, new Role { Name = role.Name, Permissions = [] }, storedAccountType, newAccountType).Count == 0)
                .Select(x => x.Name);
            result.AssignableRoleNames = (await LoadRolesAsync(roleNamesInScope))
                .Where(role => _userSecurityChangeAuthorizer.GetRoleDenialReasons(User, role, storedAccountType, newAccountType).Count == 0)
                .Select(x => x.Name)
                .ToList();

            return Ok(result);
        }

        /// <summary>
        /// Get allowed login types
        /// </summary>
        [HttpGet]
        [Route("logintypes")]
        [AllowAnonymous]
        [Obsolete("Use GET api/platform/security/sign-in-methods instead.", DiagnosticId = "VC0016", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
        public ActionResult<List<LoginType>> GetLoginTypes()
        {
            var options = new List<LoginType>
            {
                new LoginType
                {
                    AuthenticationType = _passwordLoginOptions.AuthenticationType,
                    Enabled = _passwordLoginOptions.Enabled,
                    Priority = _passwordLoginOptions.Priority,
                }
            };

            var externalLoginTypes = _externalSigninProviderConfigs.Select(config => new LoginType
            {
                AuthenticationType = config.AuthenticationType,
                Enabled = true,
                Priority = config.Provider?.Priority ?? 0,
                HasLoginForm = config.Provider?.HasLoginForm ?? false,
            });

            options.AddRange(externalLoginTypes);

            return Ok(options);
        }

        /// <summary>
        /// Get available sign-in methods
        /// </summary>
        [HttpGet]
        [Route("sign-in-methods")]
        [AllowAnonymous]
        public async Task<ActionResult<IList<SignInMethod>>> GetSignInMethods()
        {
            var result = await _signInMethodService.GetSignInMethodsAsync();

            return Ok(result);
        }

        /// <summary>
        /// Get available sign-in methods with the keys of the current user
        /// </summary>
        [HttpGet]
        [Route("currentuser/sign-in-methods")]
        [Authorize]
        public async Task<ActionResult<IList<SignInMethod>>> GetCurrentUserSignInMethods()
        {
            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return Unauthorized();
            }

            var result = await _signInMethodService.GetSignInMethodsAsync(user);

            if (User.IsImpersonated())
            {
                foreach (var signInMethod in result)
                {
                    signInMethod.CanCreateKey = false;
                    signInMethod.CanRenameKey = false;
                    signInMethod.CanDeleteKey = false;
                }
            }

            return Ok(result);
        }

        /// <summary>
        /// Rename a sign-in key
        /// </summary>
        /// <param name="name">Sign-in method name</param>
        /// <param name="id">Sign-in key ID</param>
        /// <param name="request">Contains the new key name.</param>
        [HttpPut]
        [Route("currentuser/sign-in-methods/{name}/keys/{id}")]
        [Authorize]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        public async Task<ActionResult> RenameSignInKey([FromRoute] string name, [FromRoute] string id, [FromBody] SignInKeyRenameRequest request)
        {
            if (User.IsImpersonated())
            {
                return Forbid();
            }

            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return Unauthorized();
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()));
            }

            var result = await _signInMethodService.RenameKeyAsync(user, name, id, request?.Name);
            if (!result.Succeeded)
            {
                return BadRequest(result);
            }

            return NoContent();
        }

        /// <summary>
        /// Delete a sign-in key
        /// </summary>
        /// <param name="name">Sign-in method name</param>
        /// <param name="id">Sign-in key ID</param>
        [HttpDelete]
        [Route("currentuser/sign-in-methods/{name}/keys/{id}")]
        [Authorize]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        public async Task<ActionResult> DeleteSignInKey([FromRoute] string name, [FromRoute] string id)
        {
            if (User.IsImpersonated())
            {
                return Forbid();
            }

            var user = await GetCurrentUserAsync();
            if (user == null)
            {
                return Unauthorized();
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()));
            }

            var result = await _signInMethodService.DeleteKeyAsync(user, name, id);
            if (!result.Succeeded)
            {
                return BadRequest(result);
            }

            await TryTerminateUserSessions(user, user);

            return NoContent();
        }

        /// <summary>
        /// Get the sign-in methods of a user: whether each is enabled for the user, its keys, and what the current user may change.
        /// </summary>
        [HttpGet]
        [Route("users/{userId}/sign-in-methods")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        public async Task<ActionResult<UserSignInMethodsResult>> GetUserSignInMethods([FromRoute] string userId)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                LogUserNotFound(userId);
                return NotFound();
            }

            return Ok(await GetUserSignInMethodsResultAsync(user));
        }

        /// <summary>
        /// Enable or disable sign-in methods of a user, or return them to the defaults of the account type (IsActive null).
        /// Disabling Password removes the password; disabling any method ends the sessions of the user.
        /// </summary>
        [HttpPut]
        [Route("users/{userId}/sign-in-methods")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<UserSignInMethodsResult>> UpdateUserSignInMethods([FromRoute] string userId, [FromBody] IList<UserSignInMethodState> methods)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                LogUserNotFound(userId);
                return NotFound();
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            if (await RefuseSignInManagementAsync(user, PlatformPermissions.SecurityUpdateSignInMethods) is { } refusal)
            {
                return refusal;
            }

            var knownMethods = await GetAccountSignInMethodsAsync(user);
            var states = (methods ?? [])
                .Where(x => !string.IsNullOrEmpty(x?.Name))
                .DistinctBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var unknown = states.Where(x => !knownMethods.Any(m => m.Name.EqualsIgnoreCase(x.Name))).Select(x => x.Name).ToList();
            if (unknown.Count > 0)
            {
                return BadRequest(new SecurityResult { Errors = [$"Unknown sign-in methods: {string.Join(", ", unknown)}."] });
            }

            // Stored with the method's own name, whatever the case of the request: some queries compare names exactly
            states = states
                .Select(x => new UserSignInMethodState { Name = knownMethods.First(m => m.Name.EqualsIgnoreCase(x.Name)).Name, IsActive = x.IsActive })
                .ToList();

            if (await RefuseOwnMethodsTurnedOnAsync(user, knownMethods, states) is { } ownRefusal)
            {
                return ownRefusal;
            }

            var (changedUser, error) = await ApplySignInMethodStatesAsync(user, knownMethods, states);
            if (error != null)
            {
                return error;
            }

            return Ok(await GetUserSignInMethodsResultAsync(changedUser));
        }

        /// <summary>
        /// Remove a sign-in key of a user: unlink an SSO login, revoke a passkey. The last key of the user can be removed.
        /// </summary>
        [HttpDelete]
        [Route("users/{userId}/sign-in-methods/{name}/keys/{id}")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult> RemoveUserSignInKey([FromRoute] string userId, [FromRoute] string name, [FromRoute] string id)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                LogUserNotFound(userId);
                return NotFound();
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            if (await RefuseSignInManagementAsync(user, PlatformPermissions.SecurityUpdateSignInKeys) is { } refusal)
            {
                return refusal;
            }

            // A user's own last key is kept, as in DELETE currentuser/sign-in-methods/{name}/keys/{id}
            var result = IsCurrentUser(user)
                ? await _signInMethodService.DeleteKeyAsync(user, name, id)
                : await _signInMethodService.RemoveUserKeyAsync(user, name, id);
            if (!result.Succeeded)
            {
                return BadRequest(result.ToSecurityResult());
            }

            await _eventPublisher.Publish(new UserSignInKeyRemovedEvent(user.Id, name, id, User.Identity?.Name));
            user = await UserManager.FindByIdAsync(userId);
            var stampResult = await UserManager.UpdateSecurityStampAsync(user);
            await TryTerminateUserSessions(await GetCurrentUserAsync(), user);

            // The key is gone and nothing is put back, but the caller must know that cookie sessions of the user still work
            return stampResult.Succeeded
                ? NoContent()
                : BadRequest(new SecurityResult { Errors = ["The key was removed, but the user's sessions were not ended: the security stamp could not be updated."] });
        }

        /// <summary>
        /// Send the user a link to set a password. The Password method must be enabled for the user. As for a reset the
        /// user requests, the link opens the back office, so it is not sent to customers, and one link is sent per
        /// RepeatedResetPasswordTimeLimit.
        /// </summary>
        [HttpPost]
        [Route("users/{userId}/password/send-link")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<SecurityResult>> SendSetPasswordLink([FromRoute] string userId)
        {
            // The link goes to the user's own email: the caller never learns the password
            var (user, error) = await GetUserForPasswordKeyAsync(userId, PlatformPermissions.SecurityUpdateSignInKeys);
            if (error != null)
            {
                return error;
            }

            // The own password is changed with the current one, as for a temporary password
            if (IsCurrentUser(user))
            {
                return Forbidden("The password of your own account is changed with the current one: currentuser/changepassword.");
            }

            if (string.IsNullOrEmpty(user.Email))
            {
                return BadRequest(new SecurityResult { Errors = ["The user has no email address."] });
            }

            // The link opens the back office, as for a reset the user requests: customers reset passwords in the storefront
            if (IsCustomerAccount(user))
            {
                return BadRequest(new SecurityResult { Errors = ["The link opens the back office: a customer sets a password in the storefront."] });
            }

            // One link per time limit, whoever asks for it: the same limit as for a reset the user requests
            var nextRequestDate = user.LastPasswordChangeRequestDate + _passwordOptions.RepeatedResetPasswordTimeLimit;
            if (nextRequestDate > DateTime.UtcNow)
            {
                return BadRequest(new SecurityResult { Errors = [$"A password link was sent recently. The next one can be sent after {nextRequestDate.Value:u}."] });
            }

            var token = await UserManager.GeneratePasswordResetTokenAsync(user);
            var callbackUrl = GetPasswordResetCallbackUrl(user, token);
            await _eventPublisher.Publish(new UserRequestPasswordResetEvent(user, callbackUrl));

            user.LastPasswordChangeRequestDate = DateTime.UtcNow;
            await UserManager.UpdateAsync(user);

            return Ok(new SecurityResult { Succeeded = true });
        }

        /// <summary>
        /// Set a temporary password for the user, to be changed at the next sign-in. The Password method must be enabled for the user.
        /// </summary>
        [HttpPost]
        [Route("users/{userId}/password/temporary")]
        [Authorize(PlatformPermissions.SecurityQuery)]
        [ProducesResponseType(typeof(SecurityResult), StatusCodes.Status403Forbidden)]
        public async Task<ActionResult<SecurityResult>> SetTemporaryPassword([FromRoute] string userId, [FromBody] TemporaryPasswordRequest request)
        {
            if (string.IsNullOrEmpty(request?.NewPassword))
            {
                return BadRequest(new SecurityResult { Errors = ["The password is required."] });
            }

            var (user, error) = await GetUserForPasswordKeyAsync(userId, PlatformPermissions.SecurityUpdateCredentials);
            if (error != null)
            {
                return error;
            }

            // Whoever holds a session of the account must not set its password without the current one
            if (IsCurrentUser(user))
            {
                return Forbidden("The password of your own account is changed with the current one: currentuser/changepassword.");
            }

            var currentUser = await GetCurrentUserAsync();
            if (!IsAllowedToSetPasswords(currentUser))
            {
                return Forbidden(AdministratorsMayNotSetPasswords);
            }

            // A temporary password must always be replaced at the next sign-in
            var result = await SetPasswordAsync(currentUser, user, request.NewPassword, forceChange: true);

            return result.Succeeded ? Ok(result.ToSecurityResult()) : BadRequest(result.ToSecurityResult());
        }

        /// <summary>
        /// Verify user email
        /// </summary>
        /// <param name="userId"></param>
        [HttpPost]
        [Route("users/{userId}/sendVerificationEmail")]
        [Authorize(PlatformPermissions.SecurityVerifyEmail)]
        public async Task<ActionResult> SendVerificationEmail([FromRoute] string userId)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (!IsUserEditable(user.UserName))
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult());
            }

            await _eventPublisher.Publish(new UserVerificationEmailEvent(user));

            return Ok();
        }

        [HttpPost]
        [Route("users/{userId}/confirmEmail")]
        [Authorize(PlatformPermissions.SecurityConfirmEmail)]
        public async Task<ActionResult<SecurityResult>> ConfirmEmail([FromRoute] string userId, [FromBody] ConfirmEmailRequest request)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            var confirmEmailResult = await _signInManager.UserManager.ConfirmEmailAsync(user, request.Token);

            return Ok(confirmEmailResult.ToSecurityResult());
        }

        [HttpGet]
        [Route("users/{userId}/generateChangeEmailToken")]
        [Authorize(PlatformPermissions.SecurityGenerateToken)]
        public async Task<ActionResult<string>> GenerateChangeEmailToken([FromRoute] string userId, [FromQuery] string newEmail)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (await RefuseEmailChangeAsync(user) is { } refusal)
            {
                return refusal;
            }

            var token = await _signInManager.UserManager.GenerateChangeEmailTokenAsync(user, newEmail);

            return Ok(token);
        }

        [HttpGet]
        [Route("users/{userId}/generateEmailConfirmationToken")]
        [Authorize(PlatformPermissions.SecurityGenerateToken)]
        public async Task<ActionResult<string>> GenerateEmailConfirmationToken([FromRoute] string userId)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (await RefuseUserManagementAsync(user) is { } refusal)
            {
                return refusal;
            }

            var token = await _signInManager.UserManager.GenerateEmailConfirmationTokenAsync(user);

            return Ok(token);
        }

        [HttpGet]
        [Route("users/{userId}/generatePasswordResetToken")]
        [Authorize(PlatformPermissions.SecurityGenerateToken)]
        public async Task<ActionResult<string>> GeneratePasswordResetToken([FromRoute] string userId)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            // A reset token sets the password (resetpasswordconfirm): for another user it needs update:credentials
            if (await RefuseCredentialsChangeAsync(user) is { } refusal)
            {
                return refusal;
            }

            var token = await _signInManager.UserManager.GeneratePasswordResetTokenAsync(user);

            return Ok(token);
        }

        [HttpGet]
        [Route("users/{userId}/generateToken")]
        [Authorize(PlatformPermissions.SecurityGenerateToken)]
        public async Task<ActionResult<string>> GenerateUserToken([FromRoute] string userId, [FromQuery] string tokenProvider, [FromQuery] string purpose)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            if (await RefuseTokenPurposeAsync(user, purpose) is { } refusal)
            {
                return refusal;
            }

            var token = await _signInManager.UserManager.GenerateUserTokenAsync(user, tokenProvider, purpose);

            return Ok(token);
        }

        [HttpPost]
        [Route("users/{userId}/verifyToken")]
        [Authorize(PlatformPermissions.SecurityVerifyToken)]
        public async Task<ActionResult<bool>> VerifyUserToken([FromRoute] string userId, [FromBody] VerifyTokenRequest request)
        {
            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                return BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotFound()).ToSecurityResult());
            }

            var success = await _signInManager.UserManager.VerifyUserTokenAsync(user, request.TokenProvider, request.Purpose, request.Token);

            return Ok(success);
        }

        private Task<ApplicationUser> GetCurrentUserAsync()
        {
            if (string.IsNullOrEmpty(User.Identity?.Name) ||
                !User.Identity.IsAuthenticated)
            {
                return Task.FromResult<ApplicationUser>(null);
            }

            return UserManager.FindByNameAsync(User.Identity.Name);
        }

        /// <summary>
        /// The reset link opens the AngularJS admin's reset page, wherever that admin is: the site root or /apps/platform/
        /// (VirtoCommerce:PlatformUI:RootApp). Without the AngularJS admin, the admin UI at the site root, or else the first
        /// installed one: Admin Shell takes the same link.
        /// </summary>
        /// <summary>
        /// The link of the password reset e-mail: from <see cref="PasswordOptionsExtended.ResetPasswordBaseUrl"/> when it is configured,
        /// otherwise from the address of the request.
        /// </summary>
        protected virtual string GetPasswordResetCallbackUrl(ApplicationUser user, string token)
        {
            var baseUrl = _passwordOptions.ResetPasswordBaseUrl;
            if (string.IsNullOrEmpty(baseUrl))
            {
                // The request address is protected by the AllowedHosts configuration option
                // (https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/host-filtering) or by the load balancer.
                _logger.LogWarning("Password reset links are built from the address of the request. Set IdentityOptions:Password:ResetPasswordBaseUrl to the public address of the platform, or AllowedHosts to its host names.");

                baseUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}";
            }

            return $"{baseUrl.TrimEnd('/')}{GetPasswordResetPagePath()}#!/resetpassword/{user.Id}/{token}";
        }

        private string GetPasswordResetPagePath()
        {
            var adminUIs = _adminUIAppService.GetAdminUIs();

            var adminUI = adminUIs.FirstOrDefault(x => x.Id.EqualsIgnoreCase(AppManifestService.PlatformAppId))
                ?? adminUIs.FirstOrDefault(x => x.IsRoot)
                ?? adminUIs.FirstOrDefault();

            return adminUI?.Url ?? "/";
        }

        /// <summary>
        /// What a client sees of a key: its value only right after this request created it, otherwise the hint in its
        /// place, so clients that display <c>apiKey</c> show the hint. The hash stays on the server. A copy, because
        /// the service's instances are cached.
        /// </summary>
        private static UserApiKey ToApiKeyResponse(UserApiKey apiKey)
        {
            var result = AbstractTypeFactory<UserApiKey>.TryCreateInstance();
            result.Id = apiKey.Id;
            result.UserId = apiKey.UserId;
            result.UserName = apiKey.UserName;
            result.IsActive = apiKey.IsActive;
            result.CreatedDate = apiKey.CreatedDate;
            result.CreatedBy = apiKey.CreatedBy;
            result.ModifiedDate = apiKey.ModifiedDate;
            result.ModifiedBy = apiKey.ModifiedBy;
            result.ApiKeyHint = apiKey.ApiKeyHint;
            // A hashed key carries its value only from the save that set it. A row from before key hashing that is
            // not hashed yet carries its plaintext from storage, and that is never returned.
            result.ApiKey = apiKey.ApiKeyHash != null && apiKey.ApiKey != null ? apiKey.ApiKey : apiKey.ApiKeyHint;
            return result;
        }

        /// <summary>
        /// The signed-in user who sets a password for another user; administrators may do it only when
        /// PasswordChangeByAdminEnabled is set.
        /// </summary>
        private async Task<ApplicationUser> GetCurrentUserAllowedToSetPasswordsAsync()
        {
            var currentUser = await GetCurrentUserAsync() ?? throw new PlatformException("Can't find current user.");

            if (!IsAllowedToSetPasswords(currentUser))
            {
                throw new PlatformException(AdministratorsMayNotSetPasswords);
            }

            return currentUser;
        }

        private const string AdministratorsMayNotSetPasswords = "Administrators are not allowed to set passwords for users in the system.";

        /// <summary>
        /// Whether the signed-in user may set passwords for other users: administrators only when PasswordChangeByAdminEnabled is set.
        /// </summary>
        private bool IsAllowedToSetPasswords(ApplicationUser currentUser)
        {
            return currentUser != null && (!currentUser.IsAdministrator || _passwordOptions.PasswordChangeByAdminEnabled);
        }

        private async Task<IList<KeyValue>> GetSettingValuesAsync(SettingDescriptor descriptor, string languageCode)
        {
            if (!string.IsNullOrEmpty(languageCode))
            {
                return await _localizableSettingService.GetValuesAsync(descriptor.Name, languageCode);
            }

            var setting = await _settingsManager.GetObjectSettingAsync(descriptor.Name);
            return (setting?.AllowedValues ?? [])
                .Select(x => x?.ToString())
                .Where(x => !string.IsNullOrEmpty(x))
                .Select(x => new KeyValue { Key = x, Value = x })
                .ToList();
        }

        /// <summary>
        /// Every sign-in method of the platform for the account: the methods with keys of the user, and the methods a provider
        /// lists only without a user because they have no keys (a one-time code by email), with whether they are enabled for it.
        /// </summary>
        private async Task<IList<SignInMethod>> GetAccountSignInMethodsAsync(ApplicationUser user)
        {
            var methods = (await _signInMethodService.GetSignInMethodsAsync(user)).ToList();

            foreach (var method in await _signInMethodService.GetSignInMethodsAsync())
            {
                if (methods.Exists(x => x.Name.EqualsIgnoreCase(method.Name)))
                {
                    continue;
                }

                method.IsActive = await _userSignInMethodValidator.IsAllowedAsync(user, method.Name);
                method.Keys = [];
                method.CanCreateKey = false;
                method.CanRenameKey = false;
                method.CanDeleteKey = false;
                methods.Add(method);
            }

            return methods
                .OrderByDescending(x => x.Priority)
                .ThenBy(x => x.DisplayName)
                .ToList();
        }

        private async Task<UserSignInMethodsResult> GetUserSignInMethodsResultAsync(ApplicationUser user)
        {
            var schemes = await _userAuthenticationService.GetUserSchemesAsync(user.Id, clone: false) ?? [];
            var methods = (await GetAccountSignInMethodsAsync(user))
                .Select(x =>
                {
                    var method = UserSignInMethod.FromSignInMethod(x);
                    method.IsCustom = schemes.Any(s => s.Name.EqualsIgnoreCase(x.Name));
                    method.IsActiveByDefault = _userSignInMethodValidator.IsActiveByDefault(user, x.Name);
                    return method;
                })
                .ToList();

            // The account is checked once; each permission is then checked for its account type
            var canManage = IsUserEditable(user.UserName) && (await GetUserManagementDenialReasonsAsync(user)).Count == 0;
            bool IsAllowed(string permissionName) => canManage && _userSignInMethodsAuthorizer.GetDenialReasons(User, permissionName, user.UserType, user.IsAdministrator).Count == 0;

            var canUpdateMethods = IsAllowed(PlatformPermissions.SecurityUpdateSignInMethods);
            var canUpdateKeys = IsAllowed(PlatformPermissions.SecurityUpdateSignInKeys);
            // The own password is changed with the current one (currentuser/changepassword), not set
            var canSetPassword = !IsCurrentUser(user) && IsAllowed(PlatformPermissions.SecurityUpdateCredentials) && IsAllowedToSetPasswords(await GetCurrentUserAsync());

            foreach (var method in methods)
            {
                // Keys of another user are managed with the signInKeys permission and never renamed
                method.CanRenameKey = false;
                method.CanCreateKey = false;
                method.CanDeleteKey = method.CanDeleteKey && canUpdateKeys;
            }

            return new UserSignInMethodsResult
            {
                UserId = user.Id,
                UserName = user.UserName,
                AccountType = user.UserType,
                Methods = methods,
                CanUpdateMethods = canUpdateMethods,
                CanUpdateKeys = canUpdateKeys,
                CanSetPassword = canSetPassword,
                HasEmail = !string.IsNullOrEmpty(user.Email),
            };
        }

        /// <summary>
        /// The user whose password a support user sets or sends a link for: found, editable, managed by the current user
        /// with the permission for the account type (signInKeys for a link, password for a temporary password),
        /// with the Password method enabled.
        /// </summary>
        private async Task<(ApplicationUser User, ActionResult Error)> GetUserForPasswordKeyAsync(string userId, string permissionName)
        {
            if (!_passwordLoginOptions.Enabled)
            {
                return (null, BadRequest(new SecurityResult { Errors = ["Password login is disabled"] }));
            }

            var user = await UserManager.FindByIdAsync(userId);
            if (user == null)
            {
                LogUserNotFound(userId);
                return (null, NotFound());
            }

            if (!IsUserEditable(user.UserName))
            {
                LogUserForbiddenToEdit(user.UserName);
                return (null, BadRequest(IdentityResult.Failed(CommonErrorDescriber.UserNotEditable()).ToSecurityResult()));
            }

            if (await RefuseSignInManagementAsync(user, permissionName) is { } refusal)
            {
                return (null, refusal);
            }

            if (!await IsPasswordSignInAllowedAsync(user))
            {
                return (null, BadRequest(IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled()).ToSecurityResult()));
            }

            return (user, null);
        }

        /// <summary>
        /// Saves the states of the methods, then ends what the methods turned off let the user do: removes the password when
        /// Password is off, issues a new security stamp, which ends the cookie sessions too, and revokes the tokens. When
        /// the password cannot be removed, or the change would turn off every method of the caller's own account, the
        /// states are put back as they were.
        /// </summary>
        private async Task<(ApplicationUser User, ActionResult Error)> ApplySignInMethodStatesAsync(ApplicationUser user,
            IList<SignInMethod> methodsBefore, IList<UserSignInMethodState> states)
        {
            var schemesBefore = await _userAuthenticationService.GetUserSchemesAsync(user.Id);
            await SetSignInMethodStatesAsync(user.Id, states);

            if (IsCurrentUser(user) && !await HasAllowedSignInMethodAsync(user, methodsBefore))
            {
                await RestoreSignInMethodStatesAsync(user.Id, states, schemesBefore);
                return (null, BadRequest(new SecurityResult { Errors = ["At least one sign-in method of your own account must stay on."] }));
            }

            // A method returned to the defaults can be disabled by them: check what each changed method is now
            var disabledNames = await GetDisabledMethodNamesAsync(user, methodsBefore, states);

            // A Password method turned off keeps no password: enabling it again needs a new one, set by link or by a support
            // user. A request that changes Password also removes a password an earlier failed request left.
            var removesPassword = states.Any(x => x.Name.EqualsIgnoreCase(_passwordLoginOptions.AuthenticationType)) &&
                !await IsPasswordSignInAllowedAsync(user) &&
                await UserManager.HasPasswordAsync(user);

            if (disabledNames.Count == 0 && !removesPassword)
            {
                return (user, null);
            }

            IdentityResult stampResult;
            if (removesPassword)
            {
                // Removing the password also issues a new security stamp
                stampResult = await UserManager.RemovePasswordAsync(user);
                if (!stampResult.Succeeded)
                {
                    await RestoreSignInMethodStatesAsync(user.Id, states, schemesBefore);
                    return (null, BadRequest(stampResult.ToSecurityResult()));
                }

                // No password, nothing to expire: a temporary password set before must not show as expired
                user = await UserManager.FindByIdAsync(user.Id);
                await SetPasswordExpiredAsync(user, false);
            }
            else
            {
                user = await UserManager.FindByIdAsync(user.Id);
                stampResult = await UserManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    // Left off with the old stamp, a retry would find nothing newly disabled and keep the cookie sessions
                    await RestoreSignInMethodStatesAsync(user.Id, states, schemesBefore);
                    return (null, BadRequest(stampResult.ToSecurityResult()));
                }
            }

            await TryTerminateUserSessions(await GetCurrentUserAsync(), user);

            return (user, null);
        }

        /// <summary>
        /// The methods enabled before a change that are disabled after it.
        /// </summary>
        private async Task<IList<string>> GetDisabledMethodNamesAsync(ApplicationUser user, IList<SignInMethod> methodsBefore, IList<UserSignInMethodState> states)
        {
            var changedNames = methodsBefore
                .Where(x => x.IsActive && states.Any(state => state.Name.EqualsIgnoreCase(x.Name)))
                .Select(x => x.Name);

            var disabledNames = new List<string>();
            foreach (var name in changedNames)
            {
                if (!await _userSignInMethodValidator.IsAllowedAsync(user, name))
                {
                    disabledNames.Add(name);
                }
            }

            return disabledNames;
        }

        private async Task<bool> HasAllowedSignInMethodAsync(ApplicationUser user, IList<SignInMethod> methods)
        {
            foreach (var method in methods)
            {
                if (await _userSignInMethodValidator.IsAllowedAsync(user, method.Name))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Puts the stored states of the methods back: the schemes stored before, and the defaults for the methods that had none.
        /// </summary>
        private Task RestoreSignInMethodStatesAsync(string userId, IList<UserSignInMethodState> states, IList<UserAuthenticationScheme> schemesBefore)
        {
            var names = states.Select(x => x.Name).ToList();
            var restoredSchemes = schemesBefore.Where(x => names.ContainsIgnoreCase(x.Name)).ToList();
            var resetNames = names.Where(name => !schemesBefore.Any(x => x.Name.EqualsIgnoreCase(name))).ToList();

            return _userAuthenticationService.SaveUserSchemesAsync(userId, restoredSchemes, resetNames);
        }

        /// <summary>
        /// A token for the reset purpose sets the password and a token for a change-email purpose ("ChangeEmail:" and the
        /// new address) changes the email, whichever provider makes them: for another user they need the permission
        /// for that change.
        /// </summary>
        private Task<ObjectResult> RefuseTokenPurposeAsync(ApplicationUser user, string purpose)
        {
            if (purpose.EqualsIgnoreCase(UserManager<ApplicationUser>.ResetPasswordTokenPurpose))
            {
                return RefuseCredentialsChangeAsync(user);
            }

            if (purpose?.StartsWith(ChangeEmailTokenPurposePrefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                return RefuseEmailChangeAsync(user);
            }

            return RefuseUserManagementAsync(user);
        }

        private bool IsCurrentUser(ApplicationUser user)
        {
            return user.Id == UserManager.GetUserId(User);
        }

        /// <summary>
        /// Sets the password of the user with a reset token, so that it works whether the user has a password or not, then
        /// sets whether it must be changed at the next sign-in and ends the sessions of the user.
        /// </summary>
        private async Task<IdentityResult> SetPasswordAsync(ApplicationUser currentUser, ApplicationUser user, string newPassword, bool forceChange)
        {
            var token = await UserManager.GeneratePasswordResetTokenAsync(user);
            var result = await UserManager.ResetPasswordAsync(user, token, newPassword);
            if (result.Succeeded)
            {
                user = await UserManager.FindByIdAsync(user.Id);
                await SetPasswordExpiredAsync(user, MustChangePasswordAtNextSignIn(user, forceChange));
                await TryTerminateUserSessions(currentUser, user);
            }

            return result;
        }

        /// <summary>
        /// Another user's password is known to whoever set it: the user must always replace it at the next sign-in. A user's
        /// own password must be changed only when asked.
        /// </summary>
        private bool MustChangePasswordAtNextSignIn(ApplicationUser user, bool forceChange)
        {
            return forceChange || !IsCurrentUser(user);
        }

        private async Task SetPasswordExpiredAsync(ApplicationUser user, bool passwordExpired)
        {
            if (user.PasswordExpired != passwordExpired)
            {
                user.PasswordExpired = passwordExpired;
                await UserManager.UpdateAsync(user);
            }
        }

        /// <summary>
        /// Setting another user's password, like a temporary password, needs <see cref="PlatformPermissions.SecurityUpdateCredentials"/>
        /// for the account type. A user's own account needs no extra permission.
        /// </summary>
        private Task<ObjectResult> RefuseCredentialsChangeAsync(ApplicationUser user)
        {
            return IsCurrentUser(user)
                ? RefuseUserManagementAsync(user)
                : RefuseSignInManagementAsync(user, PlatformPermissions.SecurityUpdateCredentials);
        }

        /// <summary>
        /// The user of an account may turn its methods off, but not on, also not back to a default that is on: a method an
        /// administrator turned off stays off. Nor may it store a method as on that is on only by default: its own row would
        /// keep the method on when the account type defaults turn it off. A method its own row already keeps on may be sent
        /// on again. An administrator may turn its own methods on.
        /// </summary>
        private async Task<ObjectResult> RefuseOwnMethodsTurnedOnAsync(ApplicationUser user, IList<SignInMethod> knownMethods, IList<UserSignInMethodState> states)
        {
            if (!IsCurrentUser(user) || User.IsInRole(PlatformConstants.Security.SystemRoles.Administrator))
            {
                return null;
            }

            var storedOn = (await _userAuthenticationService.GetUserSchemesAsync(user.Id, clone: false) ?? [])
                .Where(scheme => scheme.IsActive)
                .Select(scheme => scheme.Name)
                .ToList();

            bool IsTurnedOn(UserSignInMethodState state) => state.IsActive switch
            {
                true => !storedOn.Exists(name => name.EqualsIgnoreCase(state.Name)),
                null => knownMethods.Any(method => method.Name.EqualsIgnoreCase(state.Name) && !method.IsActive) &&
                        _userSignInMethodValidator.IsActiveByDefault(user, state.Name),
                _ => false,
            };

            var turnedOn = states.Where(IsTurnedOn).Select(state => state.Name).ToList();

            return turnedOn.Count > 0
                ? Forbidden($"Sign-in methods of your own account can be turned off, not on: {string.Join(", ", turnedOn)}.")
                : null;
        }

        /// <summary>
        /// The password endpoints for any user (<c>users/{userName}/changepassword</c>, <c>resetpassword</c>) need only
        /// <see cref="PlatformPermissions.SecurityQuery"/>, and another user's password the permission of the action. For the
        /// user's own account they keep needing <see cref="PlatformPermissions.SecurityUpdate"/>, as before: the account's own
        /// endpoint is <c>currentuser/changepassword</c>.
        /// </summary>
        private async Task<ObjectResult> RefuseOwnPasswordWithoutUpdateAsync(ApplicationUser user)
        {
            return IsCurrentUser(user) && !await HasPermissionAsync(PlatformPermissions.SecurityUpdate)
                ? Forbidden($"The {PlatformPermissions.SecurityUpdate} permission is required.")
                : null;
        }

        /// <summary>
        /// Changing another user's email needs <see cref="PlatformPermissions.SecurityUpdateCredentials"/> for the account type,
        /// like a rename: an SSO sign-in links an unlinked external identity to the account with its email, and a set-password
        /// link goes to that email. A user's own account needs no extra permission.
        /// </summary>
        private Task<ObjectResult> RefuseEmailChangeAsync(ApplicationUser user)
        {
            return RefuseCredentialsChangeAsync(user);
        }

        /// <summary>
        /// External logins sent with a user update replace the stored ones. For another user, removing one is unlinking a
        /// sign-in key (<see cref="PlatformPermissions.SecurityUpdateSignInKeys"/>), and adding one lets its owner sign in as
        /// the user, like setting a password (<see cref="PlatformPermissions.SecurityUpdateCredentials"/>). No logins in the
        /// request keeps the stored ones.
        /// </summary>
        private async Task<ObjectResult> RefuseLoginsChangeAsync(ApplicationUser storedUser, IList<ApplicationUserLogin> requestedLogins)
        {
            if (requestedLogins == null || IsCurrentUser(storedUser))
            {
                return null;
            }

            var storedLogins = storedUser.Logins ?? [];
            static bool Same(ApplicationUserLogin x, ApplicationUserLogin y) => x?.LoginProvider == y?.LoginProvider && x?.ProviderKey == y?.ProviderKey;

            if (storedLogins.Any(x => !requestedLogins.Any(y => Same(x, y)))
                && await RefuseSignInManagementAsync(storedUser, PlatformPermissions.SecurityUpdateSignInKeys) is { } removeRefusal)
            {
                return removeRefusal;
            }

            if (requestedLogins.Any(x => !storedLogins.Any(y => Same(x, y))))
            {
                return await RefuseSignInManagementAsync(storedUser, PlatformPermissions.SecurityUpdateCredentials);
            }

            return null;
        }

        private async Task<ObjectResult> RefuseSignInManagementAsync(ApplicationUser user, string permissionName)
        {
            var denials = await GetSignInManagementDenialReasonsAsync(user, permissionName);
            return denials.Count > 0 ? Forbidden(denials) : null;
        }

        /// <summary>
        /// The permission must allow the account type of the user, and the current user must be able to manage the account
        /// (see <see cref="GetUserManagementDenialReasonsAsync"/>): a support user cannot take over an account with more access than its own.
        /// </summary>
        private async Task<IList<string>> GetSignInManagementDenialReasonsAsync(ApplicationUser user, string permissionName)
        {
            var denials = _userSignInMethodsAuthorizer.GetDenialReasons(User, permissionName, user.UserType, user.IsAdministrator);
            if (denials.Count > 0)
            {
                return denials;
            }

            return await GetUserManagementDenialReasonsAsync(user);
        }

        private async Task SetSignInMethodStatesAsync(string userId, IList<UserSignInMethodState> states)
        {
            var schemes = states
                .Where(x => x.IsActive.HasValue)
                .Select(x =>
                {
                    var scheme = AbstractTypeFactory<UserAuthenticationScheme>.TryCreateInstance();
                    scheme.Name = x.Name;
                    scheme.IsActive = x.IsActive.Value;
                    return scheme;
                })
                .ToList();

            var defaultNames = states
                .Where(x => !x.IsActive.HasValue)
                .Select(x => x.Name)
                .ToList();

            await _userAuthenticationService.SaveUserSchemesAsync(userId, schemes, defaultNames);
        }

        private Task<bool> IsPasswordSignInAllowedAsync(ApplicationUser user)
        {
            return _userSignInMethodValidator.IsAllowedAsync(user, _passwordLoginOptions.AuthenticationType);
        }

        /// <summary>
        /// A back-office password link is not for customers. The administrator the initial migrations insert has no account
        /// type, and the link is the way back in for it.
        /// </summary>
        private static bool IsCustomerAccount(ApplicationUser user)
        {
            return !user.IsAdministrator && IsCustomerAccountType(user.UserType);
        }

        private static bool IsCustomerAccountType(string accountType)
        {
            return string.IsNullOrEmpty(accountType) || accountType.EqualsIgnoreCase(nameof(UserType.Customer));
        }

        private async Task<bool> HasPermissionAsync(string permission)
        {
            return (await _authorizationService.AuthorizeAsync(User, permission)).Succeeded;
        }

        /// <summary>
        /// A 403 with the reasons the current user may not manage the account of <paramref name="user"/>; null when it may.
        /// </summary>
        private async Task<ObjectResult> RefuseUserManagementAsync(ApplicationUser user)
        {
            var denials = await GetUserManagementDenialReasonsAsync(user);
            return denials.Count > 0 ? Forbidden(denials) : null;
        }

        /// <summary>
        /// Reasons the current user may not manage the account of <paramref name="user"/>; none for the current user's own
        /// account or a user that is not found.
        /// </summary>
        private async Task<IList<string>> GetUserManagementDenialReasonsAsync(ApplicationUser user)
        {
            if (user == null || user.Id == UserManager.GetUserId(User))
            {
                return [];
            }

            var roles = await LoadRolesAsync(await UserManager.GetRolesAsync(user));
            return _userAccountManagementAuthorizer.GetDenialReasons(User, user, roles);
        }

        private async Task<IList<string>> GetUserUpdateDenialReasonsAsync(ApplicationUser storedUser, ApplicationUser user)
        {
            var change = new UserSecurityChange
            {
                StoredIsAdministrator = storedUser.IsAdministrator,
                NewIsAdministrator = user.IsAdministrator,
                StoredAccountType = storedUser.UserType,
                NewAccountType = user.UserType,
            };

            // Roles = null keeps the stored roles. Role names are compared case-insensitively, the way
            // CustomUserManager.UpdateUserRolesAsync applies them: a change of case only is no change.
            var storedRoleNames = await UserManager.GetRolesAsync(storedUser) ?? [];
            var newRoleNames = user.Roles?.Where(x => x?.Name != null).Select(x => x.Name).ToList() ?? storedRoleNames;

            change.AddedRoles = await LoadRolesAsync(newRoleNames.Except(storedRoleNames, StringComparer.OrdinalIgnoreCase));
            change.RemovedRoles = await LoadRolesAsync(storedRoleNames.Except(newRoleNames, StringComparer.OrdinalIgnoreCase));
            change.KeptRoles = await LoadRolesAsync(storedRoleNames.Intersect(newRoleNames, StringComparer.OrdinalIgnoreCase));

            return _userSecurityChangeAuthorizer.GetDenialReasons(User, change);
        }

        /// <summary>
        /// The roles with these names and their stored permissions; a role that does not exist has no permissions. The
        /// permissions sent in a request are never used: the checks need what the role really gives.
        /// </summary>
        private async Task<IList<Role>> LoadRolesAsync(IEnumerable<string> roleNames)
        {
            var result = new List<Role>();
            foreach (var roleName in (roleNames ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                result.Add(await _roleManager.FindByNameAsync(roleName) ?? new Role { Name = roleName, Permissions = [] });
            }

            return result;
        }

        /// <summary>
        /// Drops what the server sets on a new account: a request body must not choose the password hash,
        /// the stamps or role memberships.
        /// </summary>
        private static void ClearServerOwnedFields(ApplicationUser newUser)
        {
            newUser.UserRoles = null;
            newUser.PasswordHash = null;
            newUser.SecurityStamp = null;
            newUser.ConcurrencyStamp = Guid.NewGuid().ToString();
        }

        private ObjectResult Forbidden(string error)
        {
            return Forbidden([error]);
        }

        private ObjectResult Forbidden(IList<string> errors)
        {
            // The reasons hold names from the request: no line breaks in the log
            var reasons = string.Join(" ", errors).Replace("\r", " ").Replace("\n", " ");
            _logger.LogWarning("Request of {user} refused: {reasons}", UserManager.SanitizeUserName(User.Identity?.Name), reasons);
            return StatusCode(StatusCodes.Status403Forbidden, new SecurityResult { Succeeded = false, Errors = errors });
        }

        private bool IsUserEditable(string userName)
        {
            return _securityOptions.NonEditableUsers?.FirstOrDefault(x => x.EqualsIgnoreCase(userName)) == null;
        }

        private void LogUserNotFound(string idOrName)
        {
            var sanitizedUserName = UserManager.SanitizeUserName(idOrName);
            _logger.LogWarning("User {user} not found.", sanitizedUserName);
        }

        private void LogUserForbiddenToEdit(string idOrName)
        {
            var sanitizedUserName = UserManager.SanitizeUserName(idOrName);
            _logger.LogWarning("User {user} is forbidden to edit.", sanitizedUserName);
        }

        // The API never returns the password hash or the security stamp
        private static ApplicationUser ReduceUserDetails(ApplicationUser user)
        {
            var result = user?.CloneTyped();
            if (result == null)
            {
                return null;
            }

            result.PasswordHash = null;
            result.SecurityStamp = null;

            return result;
        }

        private static List<ApplicationUser> ReduceUsersDetails(IList<ApplicationUser> users)
        {
            return users?.Select(ReduceUserDetails).ToList();
        }

        private async Task<IdentityResult> ValidatePassword(ApplicationUser user, string password)
        {
            var errors = new List<IdentityError>();
            var isValid = true;
            foreach (var passwordValidator in UserManager.PasswordValidators)
            {
                var identityResult = await passwordValidator.ValidateAsync(UserManager, user, password);
                if (!identityResult.Succeeded)
                {
                    errors.AddRange(identityResult.Errors);
                    isValid = false;
                }
            }

            var result = isValid ? IdentityResult.Success : IdentityResult.Failed(errors.ToArray());
            return result;
        }

        /// <summary>
        /// Records a sign-in attempt for audit. Publishing is non-blocking (the handler hands the row to a
        /// buffered writer), so the user-found and user-not-found branches do the same amount of synchronous
        /// work — turning this into a direct database write would reopen the user-enumeration timing side
        /// channel that <see cref="DelayedResponse"/> exists to close.
        /// </summary>
        private Task PublishSignInAttempt(
            string userName,
            ApplicationUser user,
            bool succeeded,
            string failureReason,
            string signInType = SignInType.Password)
        {
            return _eventPublisher.Publish(new UserSignInAttemptEvent
            {
                UserName = userName,
                UserId = user?.Id,
                Succeeded = succeeded,
                FailureReason = failureReason,
                SignInType = signInType,
                StoreId = user?.StoreId,
                MemberId = user?.MemberId,
                SessionId = User.FindFirstValue(Claims.Private.AuthorizationId),
            });
        }

        private async Task<bool> RefuseSignInWithoutSecondFactorAsync(ApplicationUser user)
        {
            if (!await _twoFactorSignInService.IsTwoFactorRequiredAsync(user) ||
                await _signInManager.IsTwoFactorClientRememberedAsync(user))
            {
                return false;
            }

            await _signInManager.SignOutAsync();

            return true;
        }

        private async Task<string> GetFailureReasonAsync(SignInResult result)
        {
            if (result.RequiresTwoFactor && !_twoFactorSignInService.IsTwoFactorAvailable)
            {
                await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme);
                return SignInFailureReason.TwoFactorUnavailable;
            }

            return ToFailureReason(result);
        }

        private static string ToFailureReason(SignInResult result)
        {
            if (result.IsLockedOut)
            {
                return SignInFailureReason.LockedOut;
            }

            if (result.IsNotAllowed)
            {
                return SignInFailureReason.NotAllowed;
            }

            if (result.RequiresTwoFactor)
            {
                return SignInFailureReason.RequiresTwoFactor;
            }

            return SignInFailureReason.InvalidPassword;
        }

        private Task SetLastLoginDate(ApplicationUser user)
        {
            user.LastLoginDate = DateTime.UtcNow;
            return _signInManager.UserManager.UpdateAsync(user);
        }

        private async Task TryTerminateUserSessions(ApplicationUser currentUser, ApplicationUser sourceUser)
        {
            try
            {
                // try to clear user tokens for the user
                var terminateSessionsRequest = new TerminateUserSessionsRequest
                {
                    UserId = sourceUser.Id,
                };

                // except the current session if password change was requested by the current user
                // if current user is not passed then we remove all sessions
                if (currentUser != null && sourceUser.Id.EqualsIgnoreCase(currentUser.Id))
                {
                    var session = User.FindFirstValue(Claims.Private.AuthorizationId);
                    if (!session.IsNullOrEmpty())
                    {
                        terminateSessionsRequest.ExcludedSessionGroupIds = [session];
                    }
                }

                await _userSessionsService.TerminateUserSessions(terminateSessionsRequest);
            }
            catch (Exception ex)
            {
                var sourceUserId = sourceUser.Id;
                _logger.LogError(ex, "Failed to terminate sessions for user {userId}.", sourceUserId);
            }
        }
    }
}
