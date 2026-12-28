using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.ExternalSignIn;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.Platform.Security.Exceptions;
using VirtoCommerce.Platform.Security.Extensions;
using VirtoCommerce.Platform.Security.Model.OpenIddict;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.Platform.Security.OpenIddict.ClientRegistration;
using VirtoCommerce.Platform.Security.SignInMethods;
using VirtoCommerce.Platform.Web.ActionConstraints;
using VirtoCommerce.Platform.Web.Extensions;
using VirtoCommerce.Platform.Web.Model;
using VirtoCommerce.Platform.Web.Security;
using static OpenIddict.Abstractions.OpenIddictConstants;
using MvcSignInResult = Microsoft.AspNetCore.Mvc.SignInResult;

namespace VirtoCommerce.Platform.Web.Controllers.Api
{
    public class AuthorizationController : Controller
    {
        private readonly OpenIddictApplicationManager<VirtoOpenIddictEntityFrameworkCoreApplication> _applicationManager;
        private readonly IdentityOptions _identityOptions;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly PasswordLoginOptions _passwordLoginOptions;
        private readonly IEventPublisher _eventPublisher;
        private readonly List<ITokenRequestValidator> _requestValidators;
        private readonly IEnumerable<ITokenClaimProvider> _claimProviders;
        private readonly IEnumerable<ITokenRequestHandler> _requestHandlers;
        private readonly IEnumerable<IGrantTypeHandler> _grantTypeHandlers;
        private readonly ITwoFactorSignInService _twoFactorSignInService;
        private readonly OpenIddictTokenManager<VirtoOpenIddictEntityFrameworkCoreToken> _tokenManager;
        private readonly IAuthorizationService _authorizationService;
        private readonly IExternalSignInService _externalSignInService;
        private readonly IOpenIddictAuthorizationManager _authorizationManager;
        private readonly IOpenIddictScopeManager _scopeManager;
        private readonly IOAuthLoginPathProvider _oauthLoginPathProvider;
        private readonly ICaptchaGuard _captchaGuard;

        public AuthorizationController(
            OpenIddictApplicationManager<VirtoOpenIddictEntityFrameworkCoreApplication> applicationManager,
            IOptions<IdentityOptions> identityOptions,
            SignInManager<ApplicationUser> signInManager,
            IOptions<PasswordLoginOptions> passwordLoginOptions,
            IEventPublisher eventPublisher,
            IEnumerable<ITokenRequestValidator> requestValidators,
            IEnumerable<ITokenClaimProvider> claimProviders,
            IEnumerable<ITokenRequestHandler> requestHandlers,
            IEnumerable<IGrantTypeHandler> grantTypeHandlers,
            ITwoFactorSignInService twoFactorSignInService,
            OpenIddictTokenManager<VirtoOpenIddictEntityFrameworkCoreToken> tokenManager,
            IAuthorizationService authorizationService,
            IExternalSignInService externalSignInService,
            IOpenIddictAuthorizationManager authorizationManager,
            IOpenIddictScopeManager scopeManager,
            IOAuthLoginPathProvider oauthLoginPathProvider,
            ICaptchaGuard captchaGuard = null)
        {
            _applicationManager = applicationManager;
            _identityOptions = identityOptions.Value;
            _passwordLoginOptions = passwordLoginOptions.Value;
            _signInManager = signInManager;
            _userManager = _signInManager.UserManager;
            _eventPublisher = eventPublisher;
            _requestValidators = requestValidators.OrderByDescending(x => x.Priority).ThenBy(x => x.GetType().Name).ToList();
            _claimProviders = claimProviders;
            _requestHandlers = requestHandlers;
            _grantTypeHandlers = grantTypeHandlers;
            _twoFactorSignInService = twoFactorSignInService;
            _tokenManager = tokenManager;
            _authorizationService = authorizationService;
            _externalSignInService = externalSignInService;
            _authorizationManager = authorizationManager;
            _scopeManager = scopeManager;
            _oauthLoginPathProvider = oauthLoginPathProvider;
            // Optional so code that builds the controller itself keeps compiling; the platform always registers a guard
            _captchaGuard = captchaGuard ?? new NullCaptchaGuard();
        }

        [HttpPost("~/revoke/token")]
        public async Task<ActionResult> RevokeCurrentUserToken()
        {
            // Same claims as everywhere else that reads them, named rather than spelled out: "oi_au_id"
            // and "oi_tkn_id" are what these constants hold, and the two spellings sitting side by side
            // in one controller read as if they were different claims.
            var tokenId = HttpContext.User.GetClaim(Claims.Private.TokenId);
            var authId = HttpContext.User.GetClaim(Claims.Private.AuthorizationId);

            if (authId != null)
            {
                var tokens = _tokenManager.FindByAuthorizationIdAsync(authId);
                await foreach (var token in tokens)
                {
                    await _tokenManager.TryRevokeAsync(token);
                }
            }
            else if (tokenId != null)
            {
                var token = await _tokenManager.FindByIdAsync(tokenId);
                if (token?.Authorization != null)
                {
                    foreach (var authorizationToken in token.Authorization.Tokens)
                    {
                        await _tokenManager.TryRevokeAsync(authorizationToken);
                    }
                }
            }

            if (await GetOAuthLoginPathAsync() != null)
            {
                await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
            }

            return Ok();
        }

        /// <summary>
        /// Sign in with a cookie
        /// </summary>
        /// <remarks>
        /// Accepts the same parameters as the token endpoint, so every grant type registered for it also signs in with a cookie.
        /// </remarks>
        /// <param name="parameters">Token request parameters, including grant_type.</param>
        [HttpPost("~/api/platform/security/sign-in")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        [ProducesResponseType(typeof(TokenResponse), StatusCodes.Status400BadRequest)]
        public async Task<ActionResult> SignIn([FromBody] Dictionary<string, string> parameters)
        {
            var request = new OpenIddictRequest(parameters ?? []);

            var captchaRefusal = await CheckCaptchaAsync(request);
            if (captchaRefusal != null)
            {
                return captchaRefusal;
            }

            var grantTypeHandler = _grantTypeHandlers.LastOrDefault(x => x.GrantType == request.GrantType);
            if (grantTypeHandler == null)
            {
                return BadRequest(SecurityErrorDescriber.UnsupportedGrantType());
            }

            var context = new TokenRequestContext
            {
                AuthenticationScheme = IdentityConstants.ApplicationScheme,
                Request = request,
                DetailedErrors = _passwordLoginOptions.DetailedErrors,
            };

            var result = await grantTypeHandler.HandleAsync(context);
            if (result is not MvcSignInResult signInResult)
            {
                return result;
            }

            await HttpContext.SignInAsync(signInResult.AuthenticationScheme, signInResult.Principal, signInResult.Properties);

            return NoContent();
        }

        #region Password, authorization code and refresh token flows
        // Note: to support non-interactive flows like password,
        // you must provide your own token endpoint action:

        [HttpPost("~/connect/token"), Produces("application/json")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(OpenIddictResponse))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(OpenIddictResponse))]
        // Be aware: look into OpenIDEndpointDescriptionFilter to know parameters description for the swagger document about this endpoint
        public async Task<ActionResult> Exchange()
        {
            var openIdConnectRequest = HttpContext.GetOpenIddictServerRequest();

            var context = new TokenRequestContext
            {
                AuthenticationScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                Request = openIdConnectRequest,
                DetailedErrors = _passwordLoginOptions.DetailedErrors,
            };

            var captchaRefusal = await CheckCaptchaAsync(openIdConnectRequest);
            if (captchaRefusal != null)
            {
                return captchaRefusal;
            }

            var grantTypeHandler = _grantTypeHandlers.LastOrDefault(x => x.GrantType == openIdConnectRequest.GrantType);
            if (grantTypeHandler != null)
            {
                return await grantTypeHandler.HandleAsync(context);
            }

            if (openIdConnectRequest.IsPasswordGrantType())
            {
                // Measure the duration of a succeeded response and delay subsequent failed responses to prevent timing attacks
                var delayedResponse = DelayedResponse.Create(nameof(AuthorizationController), nameof(Exchange), "Password");

                var user = await _userManager.FindByNameAsync(openIdConnectRequest.Username);

                // Allows signin to back office by either username (login) or email if IdentityOptions.User.RequireUniqueEmail is True.
                if (user is null && _identityOptions.User.RequireUniqueEmail)
                {
                    try
                    {
                        user = await _userManager.FindByEmailAsync(openIdConnectRequest.Username);
                    }
                    catch (DuplicateEmailException)
                    {
                        await PublishSignInAttempt(openIdConnectRequest.Username, user: null, succeeded: false,
                            SignInFailureReason.DuplicateEmail, openIdConnectRequest.ClientId);
                        await delayedResponse.FailAsync();
                        return BadRequest(SecurityErrorDescriber.DuplicateEmailLoginAttempt());
                    }
                }

                if (user is null)
                {
                    await PublishSignInAttempt(openIdConnectRequest.Username, user: null, succeeded: false,
                        SignInFailureReason.UserNotFound, openIdConnectRequest.ClientId);
                    await delayedResponse.FailAsync();
                    return BadRequest(SecurityErrorDescriber.LoginFailed());
                }

                if (!_passwordLoginOptions.Enabled && !user.IsAdministrator)
                {
                    await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                        SignInFailureReason.PasswordLoginDisabled, openIdConnectRequest.ClientId);
                    await delayedResponse.FailAsync();
                    return BadRequest(SecurityErrorDescriber.PasswordLoginDisabled());
                }

                // Password sign-in can be disabled for the user. The password is not checked then: the response is that of a
                // wrong password, with detailed errors on too, so it confirms no password and nothing counts toward the lockout.
                // The sign-in log has the real reason.
                var passwordDenialReason = await (HttpContext?.RequestServices).GetSignInMethodDenialReasonAsync(user, _passwordLoginOptions.AuthenticationType);
                if (passwordDenialReason != null)
                {
                    await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                        passwordDenialReason, openIdConnectRequest.ClientId);
                    await delayedResponse.FailAsync();
                    return BadRequest(SecurityErrorDescriber.LoginFailed());
                }

                // Validate the username/password parameters and ensure the account is not locked out.
                try
                {
                    context.SignInResult = await _signInManager.CheckPasswordSignInAsync(user, openIdConnectRequest.Password, lockoutOnFailure: true);
                }
                catch (DuplicateEmailException)
                {
                    await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                        SignInFailureReason.DuplicateEmail, openIdConnectRequest.ClientId);
                    await delayedResponse.FailAsync();
                    return BadRequest(SecurityErrorDescriber.DuplicateEmailLoginAttempt());
                }

                if (!context.SignInResult.Succeeded)
                {
                    await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                        ToFailureReason(context.SignInResult), openIdConnectRequest.ClientId);

                    await delayedResponse.FailAsync();

                    return BadRequest(context.DetailedErrors && context.SignInResult.IsLockedOut
                        ? SecurityErrorDescriber.GetLockoutError(user)
                        : SecurityErrorDescriber.LoginFailed());
                }

                context.User = user.CloneTyped();

                if (context.SignInResult.Succeeded && await _twoFactorSignInService.IsTwoFactorRequiredAsync(user))
                {
                    context.DelayedResponse = delayedResponse;
                    var challengeResult = await _twoFactorSignInService.ChallengeAsync(context);
                    await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                        context.FailureReason, openIdConnectRequest.ClientId);
                    await delayedResponse.FailAsync();
                    return challengeResult;
                }

                foreach (var requestValidator in _requestValidators)
                {
                    var errors = await requestValidator.ValidateAsync(context);
                    if (errors.Count > 0)
                    {
                        await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: false,
                            ToFailureReason(context.SignInResult), openIdConnectRequest.ClientId);
                        await delayedResponse.FailAsync();
                        return BadRequest(errors.First());
                    }
                }

                await _eventPublisher.Publish(new BeforeUserLoginEvent(user));
                await HandleTokenRequest(user, context);

                // Create a new authentication ticket.
                var ticket = await CreateTicketAsync(user, context);
                ticket.Principal.SetAuthenticationMethod(SignInType.Password, [Destinations.AccessToken]);

                try
                {
                    await SetLastLoginDate(user);
                }
                catch (DuplicateEmailException)
                {
                    await delayedResponse.FailAsync();
                    return BadRequest(SecurityErrorDescriber.DuplicateEmailLoginAttempt());
                }

                await _eventPublisher.Publish(new UserLoginEvent(user));
                await PublishSignInAttempt(openIdConnectRequest.Username, user, succeeded: true,
                    failureReason: null, openIdConnectRequest.ClientId);

                await delayedResponse.SucceedAsync();

                return SignIn(ticket.Principal, ticket.Properties, ticket.AuthenticationScheme);
            }

            if (openIdConnectRequest.IsRefreshTokenGrantType() || openIdConnectRequest.IsAuthorizationCodeGrantType())
            {
                // Retrieve the claims principal stored in the authorization code/refresh token.
                var info = await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

                if (openIdConnectRequest.GetResources().Except(info.Principal.GetResources(), StringComparer.Ordinal).Any())
                {
                    return BadRequest(SecurityErrorDescriber.InvalidTarget());
                }

                if (openIdConnectRequest.IsRefreshTokenGrantType() && !await AreResourcesStillAllowedAsync(openIdConnectRequest, info.Principal))
                {
                    return BadRequest(SecurityErrorDescriber.ResourceNotAllowed());
                }

                // Retrieve the user profile corresponding to the authorization code/refresh token.
                // Note: if you want to automatically invalidate the authorization code/refresh token
                // when the user password/roles change, use _signInManager.ValidateSecurityStampAsync(info.Principal) instead.
                var user = await _userManager.GetUserAsync(info.Principal);
                if (user == null)
                {
                    return BadRequest(SecurityErrorDescriber.TokenInvalid());
                }

                // Ensure the user is still allowed to sign in.
                if (!await _signInManager.CanSignInAsync(user))
                {
                    return BadRequest(SecurityErrorDescriber.SignInNotAllowed());
                }

                if (await _userManager.IsLockedOutAsync(user))
                {
                    return BadRequest(SecurityErrorDescriber.GetLockoutError(user));
                }

                var refreshedOperatorUserId = info.Principal.FindFirstValue(PlatformConstants.Security.Claims.OperatorUserId)?.EmptyToNull();

                // A refresh extends an impersonated session, so the session's operator is checked again.
                if (refreshedOperatorUserId != null &&
                    !await IsLoginOnBehalfAllowedAsync(await _userManager.FindByIdAsync(refreshedOperatorUserId), user))
                {
                    await PublishImpersonationAttempt(
                        userName: user.UserName,
                        attemptedUserId: user.Id,
                        impersonatedUser: user,
                        operatorUserId: refreshedOperatorUserId,
                        operatorUserName: info.Principal.FindFirstValue(PlatformConstants.Security.Claims.OperatorUserName)?.EmptyToNull(),
                        succeeded: false,
                        failureReason: SignInFailureReason.Forbidden,
                        signInType: SignInType.Impersonation,
                        clientId: openIdConnectRequest.ClientId);

                    return BadRequest(SecurityErrorDescriber.TokenInvalid());
                }

                context.User = user;
                context.Principal = info.Principal;
                context.Properties = info.Properties;

                foreach (var requestValidator in _requestValidators)
                {
                    var errors = await requestValidator.ValidateAsync(context);
                    if (errors.Count > 0)
                    {
                        return BadRequest(errors.First());
                    }
                }

                await HandleTokenRequest(user, context);

                // Create a new authentication ticket, but reuse the properties stored in the
                // authorization code/refresh token, including the scopes originally granted.
                var ticket = await CreateTicketAsync(user, context);

                var destinations = new[] { Destinations.AccessToken };
                CopyClaim(info.Principal, ticket.Principal, ClaimTypes.AuthenticationMethod, destinations);
                CopyClaim(info.Principal, ticket.Principal, PlatformConstants.Security.Claims.OperatorUserId, destinations);
                CopyClaim(info.Principal, ticket.Principal, PlatformConstants.Security.Claims.OperatorUserName, destinations);

                // Keep the rotated token on the authorization the incoming one belonged to, so a session
                // holds one identity across its whole life. Without this the id is only restored by
                // OpenIddict internally and is not readable here - and the audit row below would be
                // written with a null session id, which is what broke the Active Sessions join.
                var refreshedAuthorizationId = info.Principal.GetClaim(Claims.Private.AuthorizationId);
                if (!string.IsNullOrEmpty(refreshedAuthorizationId))
                {
                    ticket.Principal.SetAuthorizationId(refreshedAuthorizationId);
                }

                // Ordinary token rotation is deliberately not audited: high volume, low value. A refresh that
                // carries operator claims is different - it is how an impersonation session extends itself.
                if (refreshedOperatorUserId != null)
                {
                    await PublishImpersonationAttempt(
                        userName: user.UserName,
                        attemptedUserId: user.Id,
                        impersonatedUser: user,
                        operatorUserId: refreshedOperatorUserId,
                        operatorUserName: info.Principal.FindFirstValue(PlatformConstants.Security.Claims.OperatorUserName)?.EmptyToNull(),
                        succeeded: true,
                        failureReason: null,
                        signInType: SignInType.Impersonation,
                        clientId: openIdConnectRequest.ClientId,
                        sessionId: refreshedAuthorizationId);
                }

                return SignIn(ticket.Principal, ticket.AuthenticationScheme);
            }

            if (openIdConnectRequest.GrantType == PlatformConstants.Security.GrantTypes.ExternalSignIn)
            {
                var signInResult = await _externalSignInService.SignInAsync();

                // Remove identity cookies regardless of the result
                await _signInManager.SignOutAsync();

                if (!signInResult.Success)
                {
                    return BadRequest(SecurityErrorDescriber.SignInNotAllowed());
                }

                if (!await _signInManager.CanSignInAsync(signInResult.User))
                {
                    return BadRequest(SecurityErrorDescriber.SignInNotAllowed());
                }

                context.User = signInResult.User.CloneTyped();

                foreach (var requestValidator in _requestValidators)
                {
                    var errors = await requestValidator.ValidateAsync(context);
                    if (errors.Count > 0)
                    {
                        return BadRequest(errors.First());
                    }
                }

                await HandleTokenRequest(signInResult.User, context);

                var ticket = await CreateTicketAsync(signInResult.User, context);
                ticket.Principal.SetAuthenticationMethod(signInResult.LoginProvider, [Destinations.AccessToken]);

                return SignIn(ticket.Principal, ticket.AuthenticationScheme);
            }

            if (openIdConnectRequest.IsClientCredentialsGrantType())
            {
                // Note: the client credentials are automatically validated by OpenIddict:
                // if client_id or client_secret are invalid, this action won't be invoked.
                var application = await _applicationManager.FindByClientIdAsync(openIdConnectRequest.ClientId, HttpContext.RequestAborted);
                if (application == null)
                {
                    return BadRequest(SecurityErrorDescriber.InvalidClient());
                }

                // Create a new authentication ticket.
                var ticket = CreateTicket(application, openIdConnectRequest);

                return SignIn(ticket.Principal, ticket.Properties, ticket.AuthenticationScheme);
            }

            if (openIdConnectRequest.IsImpersonateGrantType())
            {
                var requestedUserId = (string)openIdConnectRequest.GetParameter("user_id");

                // Only Authorized User has access for impersonation
                var user = await _userManager.GetUserAsync(User);
                if (user == null)
                {
                    // There is no operator to name, but an unauthenticated call to the impersonate
                    // grant is exactly the kind of probe an audit trail exists to surface.
                    await PublishImpersonationAttempt(
                        userName: null,
                        attemptedUserId: requestedUserId,
                        impersonatedUser: null,
                        operatorUserId: null,
                        operatorUserName: null,
                        succeeded: false,
                        failureReason: SignInFailureReason.Forbidden,
                        signInType: SignInType.Impersonation,
                        clientId: openIdConnectRequest.ClientId);

                    return Unauthorized();
                }

                var sessionOperatorUserId = User.FindFirstValue(PlatformConstants.Security.Claims.OperatorUserId)?.EmptyToNull();

                // Resolve Impersonator from claims or from current user
                var operatorUserId = sessionOperatorUserId ?? user.Id;
                var operatorUserName = User.FindFirstValue(PlatformConstants.Security.Claims.OperatorUserName)?.EmptyToNull() ?? user.UserName;

                // The audit row names the real operator whichever direction the call goes. Captured
                // before the revert branch below clears these: reading them afterwards is what made a
                // revert row record the customer as their own operator.
                var auditOperatorUserId = operatorUserId;
                var auditOperatorUserName = operatorUserName;

                ApplicationUser impersonatedUser;

                if (!string.IsNullOrEmpty(requestedUserId))
                {
                    // Find impersonated user by id
                    impersonatedUser = await _userManager.FindByIdAsync(requestedUserId);
                }
                else
                {
                    // Reset impersonation to operator
                    impersonatedUser = await _userManager.FindByIdAsync(operatorUserId);
                    operatorUserId = string.Empty;
                    operatorUserName = string.Empty;
                }

                // An empty operatorUserId at this point means the call reverted the operator back to themselves.
                var isRevert = string.IsNullOrEmpty(operatorUserId);
                var auditSignInType = isRevert ? SignInType.ImpersonationRevert : SignInType.Impersonation;

                // Both row types are about the customer account: the one being entered on a grant, the
                // one being left on a revert - which is the account this request authenticated as.
                var auditUser = isRevert ? user : impersonatedUser;

                // Returning from an impersonated session to its operator needs no permission.
                var isSessionRevert = isRevert && sessionOperatorUserId != null;

                // An impersonated session carries the impersonated user's permissions, so the check runs for its operator.
                var loginOnBehalfOperator = sessionOperatorUserId != null
                    ? await _userManager.FindByIdAsync(sessionOperatorUserId)
                    : user;

                if (!isSessionRevert && !await IsLoginOnBehalfAllowedAsync(loginOnBehalfOperator, impersonatedUser))
                {
                    await PublishImpersonationAttempt(
                        userName: null,
                        attemptedUserId: requestedUserId,
                        impersonatedUser: null,
                        operatorUserId: auditOperatorUserId,
                        operatorUserName: auditOperatorUserName,
                        succeeded: false,
                        failureReason: SignInFailureReason.Forbidden,
                        signInType: auditSignInType,
                        clientId: openIdConnectRequest.ClientId);

                    return Forbid();
                }

                if (impersonatedUser == null)
                {
                    await PublishImpersonationAttempt(
                        userName: auditUser?.UserName,
                        attemptedUserId: auditUser?.Id ?? requestedUserId,
                        impersonatedUser: auditUser,
                        operatorUserId: auditOperatorUserId,
                        operatorUserName: auditOperatorUserName,
                        succeeded: false,
                        failureReason: SignInFailureReason.UserNotFound,
                        signInType: auditSignInType,
                        clientId: openIdConnectRequest.ClientId);

                    return BadRequest(SecurityErrorDescriber.TokenInvalid());
                }

                if (await _userManager.IsLockedOutAsync(impersonatedUser))
                {
                    await PublishImpersonationAttempt(
                        userName: auditUser.UserName,
                        attemptedUserId: auditUser.Id,
                        impersonatedUser: auditUser,
                        operatorUserId: auditOperatorUserId,
                        operatorUserName: auditOperatorUserName,
                        succeeded: false,
                        failureReason: SignInFailureReason.LockedOut,
                        signInType: auditSignInType,
                        clientId: openIdConnectRequest.ClientId);

                    return BadRequest(SecurityErrorDescriber.GetLockoutError(impersonatedUser));
                }

                context.User = impersonatedUser.CloneTyped();

                foreach (var requestValidator in _requestValidators)
                {
                    var errors = await requestValidator.ValidateAsync(context);
                    if (errors.Count > 0)
                    {
                        await PublishImpersonationAttempt(
                            userName: auditUser.UserName,
                            attemptedUserId: auditUser.Id,
                            impersonatedUser: auditUser,
                            operatorUserId: auditOperatorUserId,
                            operatorUserName: auditOperatorUserName,
                            succeeded: false,
                            failureReason: SignInFailureReason.NotAllowed,
                            signInType: auditSignInType,
                            clientId: openIdConnectRequest.ClientId);

                        return BadRequest(errors.First());
                    }
                }

                await HandleTokenRequest(impersonatedUser, context);

                // Create a new authentication ticket, but reuse the properties stored in the
                // authorization code/refresh token, including the scopes originally granted.
                var ticket = await CreateTicketAsync(impersonatedUser, context);

                // Extend Token with custom claim for XAPI vc_xapi_impersonated_customerid
                var destinations = new[] { Destinations.AccessToken };
                ticket.Principal
                    .SetClaimWithDestinations(PlatformConstants.Security.Claims.OperatorUserId, operatorUserId, destinations)
                    .SetClaimWithDestinations(PlatformConstants.Security.Claims.OperatorUserName, operatorUserName, destinations);

                // A revert row is about the impersonated session that is ending, so it carries that
                // session's id - which is what ties it back to the grant row. A grant row needs the id
                // of the session it opens, and that only exists if we create the authorization here:
                // see AttachAuthorizationId.
                var sessionId = isRevert
                    ? User.GetClaim(Claims.Private.AuthorizationId)
                    : await AttachAuthorizationId(ticket.Principal, impersonatedUser, openIdConnectRequest.ClientId);

                await PublishImpersonationAttempt(
                    userName: auditUser.UserName,
                    attemptedUserId: auditUser.Id,
                    impersonatedUser: auditUser,
                    operatorUserId: auditOperatorUserId,
                    operatorUserName: auditOperatorUserName,
                    succeeded: true,
                    failureReason: null,
                    signInType: auditSignInType,
                    clientId: openIdConnectRequest.ClientId,
                    sessionId: sessionId);

                return SignIn(ticket.Principal, ticket.Properties, ticket.AuthenticationScheme);
            }

            return BadRequest(SecurityErrorDescriber.UnsupportedGrantType());
        }

        private async Task<bool> IsLoginOnBehalfAllowedAsync(ApplicationUser operatorUser, ApplicationUser impersonatedUser)
        {
            if (operatorUser == null || await _userManager.IsLockedOutAsync(operatorUser))
            {
                return false;
            }

            var operatorPrincipal = await _signInManager.CreateUserPrincipalAsync(operatorUser);
            var authorizationResult = await _authorizationService.AuthorizeAsync(operatorPrincipal, impersonatedUser, new LoginOnBehalfRequirement());

            return authorizationResult.Succeeded;
        }

        #endregion

        [HttpGet("~/connect/session")]
        [AllowAnonymous]
        public async Task<IActionResult> GetSessionToken([FromServices] IAntiforgery antiforgery)
        {
            if (await GetOAuthLoginPathAsync() == null)
            {
                return NotFound();
            }

            return Ok(new { RequestToken = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
        }

        [HttpPost("~/connect/session")]
        [ValidateAntiForgeryToken]
        [AllowAnonymous]
        public async Task<IActionResult> CreateSession([FromQuery] string returnUrl)
        {
            if (await GetOAuthLoginPathAsync() == null)
            {
                return NotFound();
            }

            if (!IsLocalAuthorizationReturnUrl(returnUrl) ||
                !string.Equals(Request.Headers.Origin, $"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest();
            }

            var result = await HttpContext.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            if (!result.Succeeded)
            {
                return Unauthorized();
            }

            var user = await GetStorefrontSessionUserAsync(result.Principal);
            var tokenExpiresUtc = result.Principal.GetExpirationDate();
            if (user == null || !tokenExpiresUtc.HasValue || tokenExpiresUtc <= DateTimeOffset.UtcNow)
            {
                return Unauthorized();
            }

            var expiresUtc = DateTimeOffset.UtcNow.AddMinutes(5);
            await _signInManager.SignInAsync(user, new AuthenticationProperties
            {
                AllowRefresh = false,
                IsPersistent = false,
                ExpiresUtc = tokenExpiresUtc.Value < expiresUtc ? tokenExpiresUtc.Value : expiresUtc,
                RedirectUri = returnUrl,
            });

            return NoContent();
        }

        [HttpGet("~/connect/authorize")]
        [HttpPost("~/connect/authorize")]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Authorize()
        {
            var request = GetOpenIddictServerRequest();

            // If prompt=login was specified by the client application,

            // Retrieve the user principal stored in the authentication cookie.
            // If a max_age parameter was provided, ensure that the cookie is not too old.
            // If the user principal can't be extracted or the cookie is too old, redirect the user to the login page.
            var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            var returnUrl = Request.PathBase + Request.Path + QueryString.Create(
                Request.HasFormContentType ? Request.Form.ToList() : Request.Query.ToList());
            var loginPath = await GetOAuthLoginPathAsync();
            var useStorefrontLogin = loginPath != null;

            if (!result.Succeeded || RequestHasExpired(request, result) ||
                (useStorefrontLogin && result.Properties?.RedirectUri != returnUrl))
            {
                return ChallengeLogin(request, returnUrl, loginPath);
            }

            var (user, application, authorizations) = await GetUserApplicationAuthorizationsAsync(request, result.Principal);

            var askConsentEveryTime = await AsksConsentEveryTimeAsync(application, request.RedirectUri);

            switch (await _applicationManager.GetConsentTypeAsync(application))
            {
                // If the consent is external (e.g. when authorizations are granted by a sysadmin),
                // immediately return an error if no authorization can be found in the database.
                case ConsentTypes.External when authorizations.Count == 0:
                    return ConsentNotGiven();

                // If the consent is implicit or if an authorization was found,
                // return an authorization response without displaying the consent form.
                case ConsentTypes.Implicit:
                case ConsentTypes.External when authorizations.Count != 0:
                case ConsentTypes.Explicit when authorizations.Count != 0 && !request.HasPromptValue(PromptValues.Consent) && !askConsentEveryTime:
                    return await SignInAsync(request, user, application, authorizations);

                // At this point, the consent form must be displayed and an error must be returned
                // if the client application specified prompt=none in the authorization request.
                case ConsentTypes.Explicit when request.HasPromptValue(PromptValues.None):
                case ConsentTypes.Systematic when request.HasPromptValue(PromptValues.None):
                    return Forbid(
                        authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                        properties: new AuthenticationProperties(new Dictionary<string, string>
                        {
                            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.ConsentRequired,
                            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "Interactive user consent is required.",
                        }));

                // In every other case, render the consent form.
                default:
                    return await ConsentFormAsync(request, user, application);
            }
        }

        [HttpPost("~/connect/authorize")]
        [HasFormValue("submit.Deny")]
        [ValidateAntiForgeryToken]
        [ShowConsentAgainOnExpiredForm]
        [Authorize]
        [AllowAnonymous]
        // Notify OpenIddict that the authorization grant has been denied by the resource owner
        // to redirect the user agent to the client application using the appropriate response_mode.
        public IActionResult Deny()
        {
            return Forbid(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        [HttpPost("~/connect/authorize")]
        [HasFormValue("submit.Accept")]
        [ValidateAntiForgeryToken]
        [ShowConsentAgainOnExpiredForm]
        [Authorize]
        [AllowAnonymous]
        public async Task<IActionResult> Accept()
        {
            var request = GetOpenIddictServerRequest();

            var result = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
            if (!result.Succeeded || RequestHasExpired(request, result))
            {
                return Forbid(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
            }

            var (user, application, authorizations) = await GetUserApplicationAuthorizationsAsync(request, result.Principal);

            // Note: the same check is already made in the other action but is repeated
            // here to ensure a malicious user can't abuse this POST-only endpoint and
            // force it to return a valid response without the external authorization.
            if (authorizations.Count == 0 && await _applicationManager.HasConsentTypeAsync(application, ConsentTypes.External))
            {
                return ConsentNotGiven();
            }

            return await SignInAsync(request, user, application, authorizations);
        }

        // GET: /api/userinfo
        [HttpGet("~/connect/userinfo"), HttpPost("~/connect/userinfo"), Produces("application/json")]
        [Authorize(AuthenticationSchemes = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)]
        [AllowAnonymous]
        public async Task<IActionResult> Userinfo()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return Challenge(
                    authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    properties: new AuthenticationProperties(new Dictionary<string, string>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidToken,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                            "The specified access token is bound to an account that no longer exists.",
                    }));
            }

            var claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                // Note: the "sub" claim is a mandatory claim and must be included in the JSON response.
                [Claims.Subject] = await _userManager.GetUserIdAsync(user),
                [Claims.Username] = user.UserName,
                [Claims.Name] = user.UserName
            };

            if (User.HasScope(Scopes.Email))
            {
                claims[Claims.Email] = await _userManager.GetEmailAsync(user);
                claims[Claims.EmailVerified] = await _userManager.IsEmailConfirmedAsync(user);
            }

            if (User.HasScope(Scopes.Phone))
            {
                claims[Claims.PhoneNumber] = await _userManager.GetPhoneNumberAsync(user);
                claims[Claims.PhoneNumberVerified] = await _userManager.IsPhoneNumberConfirmedAsync(user);
            }

            if (User.HasScope(Scopes.Roles))
            {
                claims[Claims.Role] = await _userManager.GetRolesAsync(user);
            }

            // Note: the complete list of standard claims supported by the OpenID Connect specification
            // can be found here: http://openid.net/specs/openid-connect-core-1_0.html#StandardClaims

            return Ok(claims);
        }

        [HttpGet("~/connect/logout")]
        public async Task<IActionResult> Logout()
        {
            // Ask ASP.NET Core Identity to delete the local and external cookies created
            // when the user agent is redirected from the external identity provider
            // after a successful authentication flow (e.g. Google or Facebook).
            await _signInManager.SignOutAsync();

            // Returning a SignOutResult will ask OpenIddict to redirect the user agent
            // to the post_logout_redirect_uri specified by the client application or to
            // the RedirectUri specified in the authentication properties if none was set.
            return SignOut(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties
                {
                    RedirectUri = "/"
                });
        }


        private static void CopyClaim(ClaimsPrincipal source, ClaimsPrincipal target, string claimType, IList<string> destinations)
        {
            var value = source.FindFirstValue(claimType);
            target.SetClaimWithDestinations(claimType, value, destinations);
        }

        /// <summary>
        /// The login path configured for the host this request arrived on: the redirect to it is
        /// relative, so a deployment with several front-ends needs the one that exists here. Null
        /// means the built-in Platform login page, which does not bind the session to one request.
        /// </summary>
        private Task<string> GetOAuthLoginPathAsync() => _oauthLoginPathProvider.GetLoginPathAsync(Request.Host.Host);

        private async Task<IActionResult> ConsentFormAsync(OpenIddictRequest request, ApplicationUser user,
            VirtoOpenIddictEntityFrameworkCoreApplication application)
        {
            HttpContext.OverrideScpFormActionUri(request.RedirectUri);
            HttpContext.DenyFraming();

            var expired = ShowConsentAgainOnExpiredFormAttribute.TakeMark(HttpContext);

            var scopes = request.GetScopes().ToList();
            var resources = request.GetResources().ToList();
            var redirect = ConsentDescriptions.GetRedirect(request.RedirectUri, Request.Host.Host);

            var registrationType = await _applicationManager.GetRegistrationTypeAsync(application);

            var model = new AuthorizeViewModel
            {
                ApplicationName = await _applicationManager.GetDisplayNameAsync(application),
                RegistrationType = registrationType,
                ClientHost = registrationType == SelfRegisteredClientConstants.ClientIdMetadataDocument ? new Uri(request.ClientId).IdnHost : null,
                ClientId = request.ClientId,
                Scope = request.Scope,
                UserName = user.UserName,
                Email = user.Email,
                Resources = resources,
                Permissions = ConsentDescriptions.GetPermissions(scopes, resources, user.Email),
                RedirectUri = request.RedirectUri,
                RedirectHost = redirect.Host,
                RedirectIsLocal = redirect.IsLocal,
                RedirectIsElsewhere = redirect.IsElsewhere,
                Expired = expired,
            };

            foreach (var name in scopes.Except(ConsentDescriptions.StandardScopes))
            {
                var scope = await _scopeManager.FindByNameAsync(name);
                model.Permissions.Add(new AuthorizePermission
                {
                    Icon = "key",
                    Title = (scope != null ? await _scopeManager.GetDisplayNameAsync(scope) : null) ?? $"Use \"{name}\"",
                    Details = scope != null ? await _scopeManager.GetDescriptionAsync(scope) : null,
                });
            }

            return View(nameof(Authorize), model);
        }

        private bool IsLocalAuthorizationReturnUrl(string returnUrl)
        {
            return Url.IsLocalUrl(returnUrl) &&
                returnUrl.StartsWith(Request.PathBase + "/connect/authorize?", StringComparison.Ordinal) &&
                !returnUrl.Contains('#');
        }

        private async Task<ApplicationUser> GetStorefrontSessionUserAsync(ClaimsPrincipal principal)
        {
            if (!principal.HasAudience("resource_server") || principal.HasClaim(claim => claim.Type == Claims.ClientId) || principal.IsImpersonated())
            {
                return null;
            }

            var user = await _userManager.GetUserAsync(principal);
            if (user == null || (user.PasswordExpired && principal.IsPasswordSignIn()) || !await _signInManager.CanSignInAsync(user) || await _userManager.IsLockedOutAsync(user))
            {
                return null;
            }

            return user;
        }

        private IActionResult ChallengeLogin(OpenIddictRequest request, string returnUrl, string loginPath)
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(
                    authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                    properties: new AuthenticationProperties(new Dictionary<string, string>
                    {
                        [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.LoginRequired,
                        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The user is not logged in.",
                    }));
            }

            if (loginPath != null)
            {
                return LocalRedirect(loginPath + QueryString.Create("returnUrl", returnUrl));
            }

            return Challenge(new AuthenticationProperties { RedirectUri = returnUrl }, IdentityConstants.ApplicationScheme);
        }

        private static bool RequestHasExpired(OpenIddictRequest request, AuthenticateResult result)
        {
            return request.MaxAge != null &&
                   result.Properties?.IssuedUtc != null &&
                   DateTimeOffset.UtcNow - result.Properties.IssuedUtc > TimeSpan.FromSeconds(request.MaxAge.Value);
        }

        /// <summary>
        /// Asks the captcha guard about an interactive sign-in before any credential is checked: the password grant and the grant types
        /// whose handler is an <see cref="IInteractiveGrantTypeHandler"/>. Returns the refusal to send, or null to go on.
        /// </summary>
        private async Task<ActionResult> CheckCaptchaAsync(OpenIddictRequest request)
        {
            if (!TryGetInteractiveSignIn(request, out var subject) || IsSignedInWithPasswordAs(request, subject))
            {
                return null;
            }

            var storeId = (string)request["storeId"];
            var operation = CaptchaConstants.Operations.SignInPrefix + request.GrantType;

            var result = await _captchaGuard.CheckAsync(new CaptchaRequest
            {
                Operation = operation,
                ScopeType = string.IsNullOrEmpty(storeId) ? null : "Store",
                ScopeId = storeId,
                Subject = subject,
                // The cookie sign-in takes the parameters as JSON, so the token can also be one of them
                Token = await Request.GetCaptchaTokenAsync(HttpContext.RequestAborted) ?? (string)request[CaptchaConstants.TokenParameterName],
            }, HttpContext.RequestAborted);

            if (!result.IsRejected)
            {
                return null;
            }

            Response.AddCaptchaResultHeader(result);
            HttpContext.SetSignInResult(operation, result.Status);

            return BadRequest(new TokenResponse
            {
                Error = Errors.InvalidRequest,
                Code = result.ErrorCode.ToLowerInvariant(),
                ErrorDescription = GetCaptchaErrorDescription(result.Status),
                Captcha = result.ToChallenge(),
            });
        }

        /// <summary>
        /// The back office signs in with a cookie and then asks for a token with the same login and password. The cookie sign-in has already
        /// been checked and a captcha token works once, so the second step asks for nothing. Another account's cookie does not help.
        /// </summary>
        private bool IsSignedInWithPasswordAs(OpenIddictRequest request, string subject)
        {
            if (!request.IsPasswordGrantType() || string.IsNullOrEmpty(subject) || User?.Identity?.IsAuthenticated != true)
            {
                return false;
            }

            var claims = _identityOptions.ClaimsIdentity;
            return string.Equals(User.FindFirstValue(claims.UserNameClaimType), subject, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(User.FindFirstValue(claims.EmailClaimType), subject, StringComparison.OrdinalIgnoreCase);
        }

        private bool TryGetInteractiveSignIn(OpenIddictRequest request, out string subject)
        {
            var handler = _grantTypeHandlers.LastOrDefault(x => x.GrantType == request.GrantType);
            subject = handler is IInteractiveGrantTypeHandler interactiveHandler ? interactiveHandler.GetSignInSubject(request) : request.Username;

            return handler is IInteractiveGrantTypeHandler || request.IsPasswordGrantType();
        }

        private static string GetCaptchaErrorDescription(CaptchaCheckStatus status)
        {
            return status switch
            {
                CaptchaCheckStatus.Required => "Captcha is required.",
                CaptchaCheckStatus.Invalid => "Captcha is invalid. Please try again.",
                _ => "Captcha check is unavailable. Please try again later.",
            };
        }

        /// <summary>
        /// Records a sign-in attempt for audit. Publishing is non-blocking (the handler hands the row to a
        /// buffered writer), so both the user-found and user-not-found branches do the same amount of
        /// synchronous work and the user-enumeration timing side channel that <see cref="DelayedResponse"/>
        /// closes stays closed.
        /// </summary>
        private Task PublishSignInAttempt(
            string userName,
            ApplicationUser user,
            bool succeeded,
            string failureReason,
            string clientId,
            string signInType = SignInType.Password)
        {
            return _eventPublisher.Publish(new UserSignInAttemptEvent
            {
                UserName = userName,
                UserId = user?.Id,
                Succeeded = succeeded,
                FailureReason = failureReason,
                SignInType = signInType,
                ClientId = clientId,
                StoreId = user?.StoreId,
                MemberId = user?.MemberId,
            });
        }

        private Task PublishImpersonationAttempt(
            string userName,
            string attemptedUserId,
            ApplicationUser impersonatedUser,
            string operatorUserId,
            string operatorUserName,
            bool succeeded,
            string failureReason,
            string signInType,
            string clientId,
            string sessionId = null)
        {
            return _eventPublisher.Publish(new UserSignInAttemptEvent
            {
                UserName = userName ?? impersonatedUser?.UserName,
                // Falls back to the id that was attempted, so a denied or unresolved target is
                // still identifiable without putting a GUID in the user name column.
                UserId = impersonatedUser?.Id ?? attemptedUserId,
                Succeeded = succeeded,
                FailureReason = failureReason,
                SignInType = signInType,
                OperatorUserId = operatorUserId,
                OperatorUserName = operatorUserName,
                ClientId = clientId,
                SessionId = sessionId,
                StoreId = impersonatedUser?.StoreId,
                MemberId = impersonatedUser?.MemberId,
            });
        }

        /// <summary>
        /// Creates the OpenIddict authorization for a session up front, attaches it to the ticket
        /// principal and returns its id, so the audit row and the Active Sessions listing agree on what
        /// identifies a session.
        /// <para>
        /// This cannot be read back instead. OpenIddict assigns the authorization id while it processes
        /// the <see cref="ControllerBase.SignIn(ClaimsPrincipal)"/> result, which is after this action has
        /// returned, so <c>Claims.Private.AuthorizationId</c> on a freshly built ticket is always null.
        /// OpenIddict honours an authorization already attached to the principal and skips creating its
        /// own ad-hoc one — the same mechanism the authorization-code path uses in <c>SignInAsync</c>.
        /// </para>
        /// <para>
        /// The type is ad-hoc to match exactly what OpenIddict would otherwise have created: a permanent
        /// authorization would outlive the session and carry remembered-consent semantics this grant has
        /// no notion of. Returns null when no refresh token is being issued, because then there is no
        /// session for Active Sessions to list and nothing to correlate.
        /// </para>
        /// </summary>
        private async Task<string> AttachAuthorizationId(ClaimsPrincipal principal, ApplicationUser user, string clientId)
        {
            if (!principal.HasScope(Scopes.OfflineAccess))
            {
                return null;
            }

            // This grant is routinely called with no client_id - the storefront sends only
            // grant_type, scope and user_id - and FindByClientIdAsync throws on a missing identifier
            // rather than returning null. Correlating the session is a nice-to-have; failing the
            // login on behalf because of it is not.
            if (string.IsNullOrEmpty(clientId))
            {
                return null;
            }

            var application = await _applicationManager.FindByClientIdAsync(clientId);
            if (application == null)
            {
                return null;
            }

            var authorization = await _authorizationManager.CreateAsync(
                principal: principal,
                subject: await _userManager.GetUserIdAsync(user),
                client: await _applicationManager.GetIdAsync(application),
                type: AuthorizationTypes.AdHoc,
                scopes: principal.GetScopes());

            var authorizationId = await _authorizationManager.GetIdAsync(authorization);
            principal.SetAuthorizationId(authorizationId);

            return authorizationId;
        }

        private static string ToFailureReason(Microsoft.AspNetCore.Identity.SignInResult result)
        {
            if (result == null)
            {
                return SignInFailureReason.InvalidPassword;
            }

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

            // A succeeded result reaching a failure publish means the credentials were fine and
            // something after the password check rejected the request - a token request validator,
            // typically an expired password. Reporting that as a bad password would send an
            // administrator hunting a credential-stuffing run that never happened.
            if (result.Succeeded)
            {
                return SignInFailureReason.NotAllowed;
            }

            return SignInFailureReason.InvalidPassword;
        }

        private OpenIddictRequest GetOpenIddictServerRequest()
        {
            return HttpContext.GetOpenIddictServerRequest() ??
                   throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        }

        private async Task<(ApplicationUser user, VirtoOpenIddictEntityFrameworkCoreApplication application, List<object> authorizations)>
            GetUserApplicationAuthorizationsAsync(OpenIddictRequest request, ClaimsPrincipal principal)
        {
            // Retrieve the profile of the logged-in user.
            var user = await _userManager.GetUserAsync(principal) ??
                       throw new InvalidOperationException("The user details cannot be retrieved.");

            // Retrieve the application details from the database.
            var application = await _applicationManager.FindByClientIdAsync(request.ClientId) ??
                              throw new InvalidOperationException("Details concerning the calling client application cannot be found.");

            // Retrieve the permanent authorizations associated with the user and the calling client application.
            var authorizations = _authorizationManager.FindAsync(
                subject: await _userManager.GetUserIdAsync(user),
                client: await _applicationManager.GetIdAsync(application),
                status: Statuses.Valid,
                type: AuthorizationTypes.Permanent,
                scopes: request.GetScopes());

            if (await _applicationManager.IsSelfRegisteredAsync(application))
            {
                var requestedResources = request.GetResources();
                authorizations = authorizations.Where(async (authorization, cancellationToken) =>
                    SelfRegisteredClientExtensions.CoversResources(
                        await _authorizationManager.GetConsentedResourcesAsync(authorization, cancellationToken), requestedResources));
            }

            return (user, application, await authorizations.ToListAsync());
        }

        private ForbidResult ConsentNotGiven()
        {
            return Forbid(
                authenticationSchemes: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                properties: new AuthenticationProperties(new Dictionary<string, string>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.ConsentRequired,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] =
                        "The logged-in user has not given consent for this application.",
                }));
        }

        private async Task<IActionResult> SignInAsync(
            OpenIddictRequest request,
            ApplicationUser user,
            VirtoOpenIddictEntityFrameworkCoreApplication application,
            List<object> authorizations)
        {
            var principal = await _signInManager.CreateUserPrincipalAsync(user);

            // Note: in this sample, the granted scopes match the requested scope,
            // but you may want to allow the user to uncheck specific scopes.
            // For that, simply restrict the list of scopes before calling SetScopes.
            principal.SetScopes(request.GetScopes());
            var requestedResources = request.GetResources();
            principal.SetResources(requestedResources.Any()
                ? requestedResources
                : await _scopeManager.ListResourcesAsync(principal.GetScopes()).ToListAsync());

            if (await _applicationManager.IsSelfRegisteredAsync(application))
            {
                application = await _applicationManager.EnsureCreatedAsync(application);
            }

            // Automatically create a permanent authorization to avoid requiring explicit consent
            // for future authorization or token requests containing the same scopes.
            var authorization = authorizations.LastOrDefault() ??
                await CreatePermanentAuthorizationAsync(principal, user, application);

            principal.SetAuthorizationId(await _authorizationManager.GetIdAsync(authorization));

            foreach (var claim in principal.Claims)
            {
                claim.SetDestinations(GetDestinations(claim, principal));
            }

            // Returning a SignInResult will ask OpenIddict to issue the appropriate access/identity tokens.
            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        private async Task<bool> AsksConsentEveryTimeAsync(object application, string redirectUri)
        {
            return Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri) && uri.IsLoopback &&
                await _applicationManager.IsSelfRegisteredAsync(application);
        }

        private async Task<bool> AreResourcesStillAllowedAsync(OpenIddictRequest request, ClaimsPrincipal principal)
        {
            var application = string.IsNullOrEmpty(request.ClientId) ? null : await _applicationManager.FindByClientIdAsync(request.ClientId);
            if (!await _applicationManager.IsSelfRegisteredAsync(application))
            {
                return true;
            }

            var resources = request.GetResources().Any() ? request.GetResources() : principal.GetResources();

            return await _applicationManager.HasResourcePermissionsAsync(application, resources);
        }

        private async Task<object> CreatePermanentAuthorizationAsync(ClaimsPrincipal principal, ApplicationUser user,
            VirtoOpenIddictEntityFrameworkCoreApplication application)
        {
            var descriptor = new OpenIddictAuthorizationDescriptor
            {
                ApplicationId = await _applicationManager.GetIdAsync(application),
                CreationDate = DateTimeOffset.UtcNow,
                Principal = principal,
                Status = Statuses.Valid,
                Subject = await _userManager.GetUserIdAsync(user),
                Type = AuthorizationTypes.Permanent,
            };

            descriptor.Scopes.UnionWith(principal.GetScopes());
            descriptor.Properties[SelfRegisteredClientConstants.ResourcesProperty] = JsonSerializer.SerializeToElement(principal.GetResources());

            return await _authorizationManager.CreateAsync(descriptor);
        }

        private static IEnumerable<string> GetDestinations(Claim claim, ClaimsPrincipal principal)
        {
            // Note: by default, claims are NOT automatically included in the access and identity tokens.
            // To allow OpenIddict to serialize them, you must attach them a destination, that specifies
            // whether they should be included in access tokens, in identity tokens or in both.

            switch (claim.Type)
            {
                case Claims.Name:
                    yield return Destinations.AccessToken;

                    if (principal.HasScope(Scopes.Profile))
                    {
                        yield return Destinations.IdentityToken;
                    }

                    yield break;

                case Claims.Email:
                    yield return Destinations.AccessToken;

                    if (principal.HasScope(Scopes.Email))
                    {
                        yield return Destinations.IdentityToken;
                    }

                    yield break;

                case Claims.Role:
                    yield return Destinations.AccessToken;

                    if (principal.HasScope(Scopes.Roles))
                    {
                        yield return Destinations.IdentityToken;
                    }

                    yield break;

                // Never include the security stamp in the access and identity tokens, as it's a secret value.
                case "AspNet.Identity.SecurityStamp":
                    yield break;

                default:
                    yield return Destinations.AccessToken;
                    yield break;
            }
        }

        private static AuthenticationTicket CreateTicket(VirtoOpenIddictEntityFrameworkCoreApplication application, OpenIddictRequest request)
        {
            // Create a new ClaimsIdentity containing the claims that
            // will be used to create an id_token, a token or a code.
            var identity = new ClaimsIdentity(
                OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
                Claims.Name,
                Claims.Role);


            // Use the client_id as the subject identifier.
            identity.SetClaim(Claims.Subject, application.ClientId);

            identity.SetClaim(Claims.Name, application.DisplayName);

            // all clients act as administrator, so only an administrator can save an application with this grant (OAuthAppsController)
            identity.SetClaim(Claims.Role, PlatformConstants.Security.SystemRoles.Administrator);

            var principal = new ClaimsPrincipal(identity);

            var requestedResources = request.GetResources();
            principal.SetResources(requestedResources.Any() ? requestedResources : ["resource_server"]);

            identity.SetDestinations(static _ => [Destinations.AccessToken, Destinations.IdentityToken]);

            // Create a new authentication ticket holding the user identity.
            var ticket = new AuthenticationTicket(
                principal,
                new AuthenticationProperties(),
                OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

            return ticket;
        }

        private async Task<AuthenticationTicket> CreateTicketAsync(ApplicationUser user, TokenRequestContext context)
        {
            // Create a new ClaimsPrincipal containing the claims that
            // will be used to create an id_token, a token or a code.
            var principal = await _signInManager.CreateUserPrincipalAsync(user);

            var reuseGrant = context.Request.IsAuthorizationCodeGrantType() || context.Request.IsRefreshTokenGrantType();
            var resources = context.Request.GetResources();
            if (reuseGrant)
            {
                principal.SetScopes(context.Principal?.GetScopes() ?? []);
                principal.SetAuthorizationId(context.Principal?.GetAuthorizationId());
            }
            else
            {
                // Set the list of scopes granted to the client application.
                // Note: the offline_access scope must be granted
                // to allow OpenIddict to return a refresh token.
                principal.SetScopes(new[]
                {
                    Scopes.OpenId,
                    Scopes.Email,
                    Scopes.Profile,
                    Scopes.OfflineAccess,
                    Scopes.Roles
                }.Intersect(context.Request.GetScopes()));

            }

            if (!resources.Any() && reuseGrant)
            {
                resources = context.Principal?.GetResources() ?? [];
            }

            principal.SetResources(resources.DefaultIfEmpty("resource_server"));

            // Note: by default, claims are NOT automatically included in the access and identity tokens.
            // To allow OpenIddict to serialize them, you must attach them a destination, that specifies
            // whether they should be included in access tokens, in identity tokens or in both.
            foreach (var claim in principal.Claims)
            {
                // Never include the security stamp in the access and identity tokens, as it's a secret value.
                if (claim.Type == _identityOptions.ClaimsIdentity.SecurityStampClaimType)
                {
                    continue;
                }

                var destinations = new List<string>
                {
                    Destinations.AccessToken
                };

                // Only add the iterated claim to the id_token if the corresponding scope was granted to the client application.
                // The other claims will only be added to the access_token, which is encrypted when using the default format.
                if (claim.Type == Claims.Name && principal.HasScope(Scopes.Profile) ||
                    claim.Type == Claims.Email && principal.HasScope(Scopes.Email) ||
                    claim.Type == Claims.Role && principal.HasScope(Scopes.Roles))
                {
                    destinations.Add(Destinations.IdentityToken);
                }

                claim.SetDestinations(destinations);
            }

            foreach (var claimProvider in _claimProviders)
            {
                await claimProvider.SetClaimsAsync(principal, context);
            }

            // Create a new authentication ticket holding the user identity.
            return new AuthenticationTicket(principal, context.Properties, context.AuthenticationScheme);
        }

        private Task<IdentityResult> SetLastLoginDate(ApplicationUser user)
        {
            user.LastLoginDate = DateTime.UtcNow;
            return _userManager.UpdateAsync(user);
        }

        private async Task HandleTokenRequest(ApplicationUser user, TokenRequestContext context)
        {
            foreach (var requestHandler in _requestHandlers)
            {
                await requestHandler.HandleAsync(user, context);
            }
        }
    }
}
