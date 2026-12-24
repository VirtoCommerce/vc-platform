using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using AutoFixture;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.ExternalSignIn;
using VirtoCommerce.Platform.Security.SignInMethods;
using VirtoCommerce.Platform.Web.Controllers.Api;
using VirtoCommerce.Platform.Web.Model.Security;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using AuthorizationOptions = VirtoCommerce.Platform.Core.Security.AuthorizationOptions;
using SignInResult = Microsoft.AspNetCore.Identity.SignInResult;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api
{
    public class SecurityControllerTests : PlatformWebMockHelper
    {
        private readonly Mock<SignInManager<ApplicationUser>> _signInManagerMock;
        private readonly Mock<UserManager<ApplicationUser>> _userManagerMock;
        private readonly Mock<RoleManager<Role>> _roleManagerMock;

        private readonly Mock<IPermissionsRegistrar> _permissionsProviderMock;
        private readonly Mock<IUserSearchService> _userSearchServiceMock;
        private readonly Mock<IRoleSearchService> _roleSearchServiceMock;
        private readonly Mock<IEventPublisher> _eventPublisherMock;
        private readonly Mock<IUserApiKeyService> _userApiKeyServiceMock;
        private readonly Mock<ILogger<SecurityController>> _logger;
        private readonly Mock<IUserSessionsSearchService> _userSessionsSearchServiceMock;
        private readonly Mock<IUserSessionsService> _userSessionsServiceMock;
        private readonly Mock<IUserLockoutService> _userLockoutServiceMock;
        private readonly Mock<IAdminUIAccessPolicy> _adminUIAccessPolicyMock;
        private readonly Mock<IUserSignInLogSearchService> _userSignInLogSearchServiceMock;
        private readonly Mock<ITwoFactorSignInService> _twoFactorSignInServiceMock;
        private readonly Mock<ISignInMethodService> _signInMethodServiceMock;
        private readonly Mock<IAdminUIAppService> _adminUIAppServiceMock = new();
        private readonly Mock<IUserAuthenticationService> _userAuthenticationServiceMock = new();
        private readonly SwitchableSignInMethodValidator _signInMethodValidator = new();

        private const string Password = "right";
        private const string TwoFactorStoreId = "mfa-store";
        private readonly ApplicationUser _twoFactorAdmin = new() { Id = "user-1", UserName = "b2badmin@test.com", StoreId = TwoFactorStoreId };
        private bool _isTwoFactorAvailable = true;
        private readonly HashSet<string> _rememberedTwoFactorClientUserIds = [];

        private readonly IEnumerable<ExternalSignInProviderConfiguration> _externalSigninProviderConfigs;

        // Controller
        private SecurityController _controller;

        public SecurityControllerTests()
        {
            _permissionsProviderMock = new Mock<IPermissionsRegistrar>();
            _userSearchServiceMock = new Mock<IUserSearchService>();
            _roleSearchServiceMock = new Mock<IRoleSearchService>();
            _eventPublisherMock = new Mock<IEventPublisher>();
            _userApiKeyServiceMock = new Mock<IUserApiKeyService>();
            _userSessionsSearchServiceMock = new Mock<IUserSessionsSearchService>();
            _userSessionsServiceMock = new Mock<IUserSessionsService>();
            _userLockoutServiceMock = new Mock<IUserLockoutService>();
            _userLockoutServiceMock.Setup(x => x.LockAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            _userLockoutServiceMock.Setup(x => x.UnlockAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            _userSignInLogSearchServiceMock = new Mock<IUserSignInLogSearchService>();
            _twoFactorSignInServiceMock = new Mock<ITwoFactorSignInService>();
            _twoFactorSignInServiceMock
                .Setup(x => x.IsTwoFactorRequiredAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync((ApplicationUser user) => user.StoreId == TwoFactorStoreId);
            _twoFactorSignInServiceMock
                .SetupGet(x => x.IsTwoFactorAvailable)
                .Returns(() => _isTwoFactorAvailable);
            _signInMethodServiceMock = new Mock<ISignInMethodService>();
            _logger = new Mock<ILogger<SecurityController>>();

            _adminUIAccessPolicyMock = new Mock<IAdminUIAccessPolicy>();
            _adminUIAccessPolicyMock
                .Setup(x => x.EvaluateAsync(It.IsAny<AdminUIAccessContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(AdminUIAccessResult.Allowed());

            _userManagerMock = new Mock<UserManager<ApplicationUser>>(
                Mock.Of<IUserStore<ApplicationUser>>(),
                /* IOptions<IdentityOptions> optionsAccessor */null,
                /* IPasswordHasher<TUser> passwordHasher */null,
                /* IEnumerable<IUserValidator<TUser>> userValidators */null,
                /* IEnumerable<IPasswordValidator<TUser>> passwordValidators */null,
                /* ILookupNormalizer keyNormalizer */null,
                /* IdentityErrorDescriber errors */null,
                /* IServiceProvider services */null,
                /* ILogger<UserManager<TUser>> logger */null);

            _roleManagerMock = new Mock<RoleManager<Role>>(
                Mock.Of<IRoleStore<Role>>(), null, null, null, null);

            _signInManagerMock = new Mock<SignInManager<ApplicationUser>>(
                _userManagerMock.Object,
                Mock.Of<IHttpContextAccessor>(),
                Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
                /* IOptions<IdentityOptions> optionsAccessor */null,
                /* ILogger<SignInManager<TUser>> logger */null,
                /* IAuthenticationSchemeProvider schemes */null,
                /* IUserConfirmation<TUser> confirmation */null);

            _externalSigninProviderConfigs = new List<ExternalSignInProviderConfiguration>();

            // Backoffice password sign-ins of the test users are answered the way VirtoSignInManager answers them.
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync((string userName) => new[] { _twoFactorAdmin }.FirstOrDefault(x => x.UserName == userName));
            _signInManagerMock
                .Setup(x => x.IsTwoFactorClientRememberedAsync(It.IsAny<ApplicationUser>()))
                .ReturnsAsync((ApplicationUser user) => _rememberedTwoFactorClientUserIds.Contains(user.Id));
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .Returns((ApplicationUser user, string password, bool _, bool _) => PasswordSignInAsync(user, password));

            _controller = CreateSecurityController();
        }

        private async Task<SignInResult> PasswordSignInAsync(ApplicationUser user, string password)
        {
            if (password != Password)
            {
                return SignInResult.Failed;
            }

            if (await _twoFactorSignInServiceMock.Object.IsTwoFactorRequiredAsync(user) &&
                !await _signInManagerMock.Object.IsTwoFactorClientRememberedAsync(user))
            {
                return SignInResult.TwoFactorRequired;
            }

            return SignInResult.Success;
        }

        private SecurityController CreateSecurityController(
            Mock<IOptions<PasswordOptionsExtended>> passwordOptions = null,
            Mock<IOptions<Core.Security.AuthorizationOptions>> securityOptions = null,
            Mock<IOptions<PasswordLoginOptions>> passwordLoginOptions = null,
            Mock<IOptions<IdentityOptions>> identityOptions = null,
            IUserSecurityChangeAuthorizer securityChangeAuthorizer = null,
            IUserAccountManagementAuthorizer accountManagementAuthorizer = null
            )
        {
            passwordOptions ??= new Mock<IOptions<PasswordOptionsExtended>> { DefaultValue = DefaultValue.Mock };

            securityOptions ??= new Mock<IOptions<Core.Security.AuthorizationOptions>> { DefaultValue = DefaultValue.Mock };

            passwordLoginOptions ??= new Mock<IOptions<PasswordLoginOptions>> { DefaultValue = DefaultValue.Mock };

            identityOptions ??= new Mock<IOptions<IdentityOptions>> { DefaultValue = DefaultValue.Mock };

            var controller = new SecurityController(
                _signInManagerMock.Object,
                _roleManagerMock.Object,
                _permissionsProviderMock.Object,
                _userSearchServiceMock.Object,
                _roleSearchServiceMock.Object,
                securityOptions.Object,
                Options.Create(new UserOptionsExtended()),
                passwordOptions.Object,
                passwordLoginOptions.Object,
                identityOptions.Object,
                _eventPublisherMock.Object,
                _userApiKeyServiceMock.Object,
                _logger.Object,
                _externalSigninProviderConfigs,
                _userSessionsSearchServiceMock.Object,
                _userSessionsServiceMock.Object,
                _adminUIAccessPolicyMock.Object,
                _userSignInLogSearchServiceMock.Object,
                _twoFactorSignInServiceMock.Object,
                _signInMethodServiceMock.Object,
                _adminUIAppServiceMock.Object,
                securityChangeAuthorizer ?? new UserSecurityChangeAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions())),
                accountManagementAuthorizer ?? new UserAccountManagementAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions())),
                CreateAuthorizationService(),
                CreateSettingsManager(),
                Mock.Of<ILocalizableSettingService>(),
                _userLockoutServiceMock.Object,
                _userAuthenticationServiceMock.Object,
                new UserSignInMethodsAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions())),
                _signInMethodValidator);

            controller.ControllerContext.HttpContext = new DefaultHttpContext();
            controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());

            return controller;
        }

        /// <summary>
        /// Makes the current principal a non-administrator user holding these permission claims
        /// (a permission with scopes is passed as "name|[scopes json]").
        /// </summary>
        private void SetCurrentPermissions(params string[] permissionClaims)
        {
            var claims = new List<Claim> { new("name", "support") };
            claims.AddRange(permissionClaims.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x)));

            _controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "authentication_type", "name", "role"));
        }

        /// <summary>
        /// Settings with their default values: account types, account statuses and their defaults.
        /// </summary>
        private static ISettingsManager CreateSettingsManager()
        {
            var settingsManager = new Mock<ISettingsManager>();
            settingsManager
                .Setup(x => x.GetObjectSettingAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync((string name, string _, string _) =>
                {
                    var descriptor = PlatformConstants.Settings.Security.AllSettings.FirstOrDefault(x => x.Name == name);
                    return descriptor == null ? null : new ObjectSettingEntry(descriptor);
                });

            return settingsManager.Object;
        }

        /// <summary>
        /// Authorizes a permission policy the way the platform does for a global permission: an administrator
        /// or a principal holding the permission claim.
        /// </summary>
        private static IAuthorizationService CreateAuthorizationService()
        {
            var authorizationService = new Mock<IAuthorizationService>();
            authorizationService
                .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<string>()))
                .ReturnsAsync((ClaimsPrincipal user, object _, string policy) =>
                    user.HasGlobalPermission(policy) ? AuthorizationResult.Success() : AuthorizationResult.Failed());
            return authorizationService.Object;
        }

        private void AddCurrentPermissions(params string[] permissionClaims)
        {
            var identity = (ClaimsIdentity)_controller.ControllerContext.HttpContext.User.Identity;
            identity!.AddClaims(permissionClaims.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x)));
        }

        private ApplicationUser SetCurrentUser(ApplicationUser currentUser)
        {
            if (currentUser?.UserName == null)
            {
                return currentUser;
            }

            // an administrator's principal carries the system role, as CustomUserClaimsPrincipalFactory gives it
            List<Claim> claims = [new Claim("name", currentUser.UserName)];
            if (currentUser.IsAdministrator)
            {
                claims.Add(new Claim("role", PlatformConstants.Security.SystemRoles.Administrator));
            }

            _controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "authentication_type", "name", "role"));

            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(userName => userName == currentUser.UserName)))
                .ReturnsAsync(currentUser);

            return currentUser;
        }

        #region Login

        [Fact]
        public async Task Login_UnknownUser_PublishesFailedAttemptWithTypedUserName()
        {
            var attempts = CaptureSignInAttempts();
            _userManagerMock.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);
            _userManagerMock.Setup(x => x.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);

            await _controller.Login(new LoginRequest { UserName = "ghost@test.com", Password = "whatever" });

            var attempt = attempts.Should().ContainSingle().Subject;
            attempt.UserName.Should().Be("ghost@test.com");
            attempt.UserId.Should().BeNull();
            attempt.Succeeded.Should().BeFalse();
            attempt.FailureReason.Should().Be(SignInFailureReason.UserNotFound);
            attempt.SignInType.Should().Be(SignInType.Password);
        }

        [Fact]
        public async Task Login_WrongPassword_PublishesInvalidPasswordWithStoreAndMember()
        {
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser
            {
                Id = "user-1",
                UserName = "b2badmin@test.com",
                StoreId = "B2B-store",
                MemberId = "member-1",
            };
            _userManagerMock.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(user);
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Failed);

            await _controller.Login(new LoginRequest { UserName = "b2badmin@test.com", Password = "wrong" });

            var attempt = attempts.Should().ContainSingle().Subject;
            attempt.UserId.Should().Be("user-1");
            attempt.FailureReason.Should().Be(SignInFailureReason.InvalidPassword);
            attempt.StoreId.Should().Be("B2B-store");
            attempt.MemberId.Should().Be("member-1");
        }

        [Fact]
        public async Task Login_LockedOut_PublishesLockedOutReason()
        {
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
            _userManagerMock.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(user);
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.LockedOut);

            await _controller.Login(new LoginRequest { UserName = "b2badmin@test.com", Password = "wrong" });

            attempts.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.LockedOut);
        }

        [Fact]
        public async Task Login_TwoFactorRequired_PublishesRequiresTwoFactorAndDoesNotCompleteSignIn()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            var request = new LoginRequest { UserName = _twoFactorAdmin.UserName, Password = Password };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SignInResult>().Which.RequiresTwoFactor.Should().BeTrue();
            attempts.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.RequiresTwoFactor);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserLoginEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Login_TwoFactorRequiredWithoutTwoFactorSignIn_PublishesTwoFactorUnavailable()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            _isTwoFactorAvailable = false;
            var authenticationService = new Mock<IAuthenticationService>();
            _controller.ControllerContext.HttpContext.RequestServices = new ServiceCollection()
                .AddSingleton(authenticationService.Object)
                .BuildServiceProvider();
            var request = new LoginRequest { UserName = _twoFactorAdmin.UserName, Password = Password };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SignInResult>().Which.RequiresTwoFactor.Should().BeTrue();
            attempts.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.TwoFactorUnavailable);
            authenticationService.Verify(x => x.SignOutAsync(It.IsAny<HttpContext>(), IdentityConstants.TwoFactorUserIdScheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        }

        [Fact]
        public async Task Login_Success_PublishesSucceededAttempt()
        {
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
            _userManagerMock.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(user);
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Success);

            await _controller.Login(new LoginRequest { UserName = "b2badmin@test.com", Password = "right" });

            var attempt = attempts.Should().ContainSingle().Subject;
            attempt.Succeeded.Should().BeTrue();
            attempt.FailureReason.Should().BeNull();
            attempt.SignInType.Should().Be(SignInType.Password);
        }

        [Fact]
        public async Task Login_SignedInWithoutRequiredSecondFactor_RefusesAndPublishesTwoFactorUnavailable()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            // A SignInManager that doesn't ask ITwoFactorSignInService lets the password through.
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Success);
            var request = new LoginRequest { UserName = _twoFactorAdmin.UserName, Password = Password };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(SignInResult.Failed);
            _signInManagerMock.Verify(x => x.SignOutAsync(), Times.Once);
            attempts.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.TwoFactorUnavailable);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserLoginEvent>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Login_TwoFactorClientRemembered_SignsIn()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            _rememberedTwoFactorClientUserIds.Add(_twoFactorAdmin.Id);
            var request = new LoginRequest { UserName = _twoFactorAdmin.UserName, Password = Password };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SignInResult>().Which.Succeeded.Should().BeTrue();
            _signInManagerMock.Verify(x => x.SignOutAsync(), Times.Never);
            attempts.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        }

        [Fact]
        public async Task SearchSignInLog_PassesCriteriaThroughAndReturnsResult()
        {
            _userSignInLogSearchServiceMock
                .Setup(x => x.SearchAsync(It.IsAny<UserSignInLogSearchCriteria>(), true))
                .ReturnsAsync(new UserSignInLogSearchResult { TotalCount = 3 });

            var response = await _controller.SearchSignInLog(new UserSignInLogSearchCriteria { Take = 20 });

            response.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeOfType<UserSignInLogSearchResult>()
                .Which.TotalCount.Should().Be(3);
        }

        [Fact]
        public async Task GetSignInLogStats_ReturnsAggregates()
        {
            _userSignInLogSearchServiceMock
                .Setup(x => x.GetStats(It.IsAny<UserSignInLogSearchCriteria>()))
                .ReturnsAsync(new UserSignInLogStats { TotalCount = 10, FailedCount = 4, ImpersonationCount = 1 });

            var response = await _controller.GetSignInLogStats(new UserSignInLogSearchCriteria());

            var stats = response.Result.Should().BeOfType<OkObjectResult>()
                .Which.Value.Should().BeOfType<UserSignInLogStats>().Subject;
            stats.FailedCount.Should().Be(4);
            stats.ImpersonationCount.Should().Be(1);
        }

        [Theory]
        [InlineData(nameof(SecurityController.SearchSignInLog))]
        [InlineData(nameof(SecurityController.GetSignInLogStats))]
        public void SignInLogEndpoints_AreGuardedByTheSignInLogPermission(string methodName)
        {
            var attribute = typeof(SecurityController)
                .GetMethod(methodName)!
                .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: false)
                .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
                .Single();

            attribute.Policy.Should().Be(PlatformConstants.Security.Permissions.SecuritySignInLogRead);
        }

        private List<UserSignInAttemptEvent> CaptureSignInAttempts()
        {
            var attempts = new List<UserSignInAttemptEvent>();

            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<UserSignInAttemptEvent>(), It.IsAny<CancellationToken>()))
                .Callback<UserSignInAttemptEvent, CancellationToken>((e, _) => attempts.Add(e))
                .Returns(Task.CompletedTask);

            return attempts;
        }

        /// <summary>
        /// If signin in manager returns fail result we should return 200 OK with succeeded = false to the client
        /// </summary>
        [Fact]
        public async Task Login_SignInFailed()
        {
            // Arrange
            var request = _fixture.Create<LoginRequest>();
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Failed);

            // Act
            var actual = await _controller.Login(request);
            var result = actual.ExtractFromOkResult();

            // Assert
            result.Should().NotBeNull();
            result.Succeeded.Should().BeFalse();
        }

        /// <summary>
        /// If signin in manager returns success result we should publish user login event
        /// and return 200 OK with succeeded = true to the client
        /// </summary>
        [Fact]
        public async Task Login_SignInSuccess()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            var request = _fixture.Create<LoginRequest>();
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Success);
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync(user);

            // Act
            var actual = await _controller.Login(request);
            var result = actual.ExtractFromOkResult();

            // Assert
            _eventPublisherMock.Verify(x => x.Publish(It.Is<UserLoginEvent>(e => e.User == user), default), Times.Once);
            result.Should().NotBeNull();
            result.Succeeded.Should().BeTrue();
        }

        /// <summary>
        /// If signin in manager returns success result, but user role is customer we should publish
        /// user login event and return 200 OK with NotAllowed = true to the client
        /// </summary>
        [Fact]
        public async Task Login_UserRoleIsCustomer()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            var request = _fixture.Create<LoginRequest>();
            _signInManagerMock
                .Setup(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()))
                .ReturnsAsync(SignInResult.Success);
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync(user);
            _userManagerMock
                .Setup(x => x.IsInRoleAsync(user, Core.PlatformConstants.Security.SystemRoles.Customer))
                .ReturnsAsync(true);

            // Act
            var actual = await _controller.Login(request);
            var result = actual.ExtractFromOkResult();

            // Assert
            _eventPublisherMock.Verify(x => x.Publish(It.Is<UserLoginEvent>(e => e.User == user), default), Times.Once);
            result.Should().NotBeNull();
            result.IsNotAllowed.Should().BeTrue();
        }

        /// <summary>
        /// If the request or its required fields are null we should return 400 Bad Request instead of throwing
        /// </summary>
        [Fact]
        public async Task Login_NullRequest_ReturnsBadRequest()
        {
            // Act
            var actual = await _controller.Login(null);

            // Assert
            actual.Result.Should().BeOfType<BadRequestResult>();
        }

        [Fact]
        public async Task Login_NullUserName_ReturnsBadRequest()
        {
            // Arrange
            var request = new LoginRequest { UserName = null, Password = "password" };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<BadRequestResult>();
        }

        [Fact]
        public async Task Login_NullPassword_ReturnsBadRequest()
        {
            // Arrange
            var request = new LoginRequest { UserName = "user", Password = null };

            // Act
            var actual = await _controller.Login(request);

            // Assert
            actual.Result.Should().BeOfType<BadRequestResult>();
        }

        #endregion Login

        #region Logout

        /// <summary>
        /// If user found we should publish logout event
        /// </summary>
        [Fact]
        public async Task Logout_UserFound()
        {
            // Arrange
            var user = SetCurrentUser(_fixture.Create<ApplicationUser>());

            // Act
            await _controller.Logout();

            // Assert
            _signInManagerMock.Verify(x => x.SignOutAsync(), Times.Once);
            _eventPublisherMock.Verify(x => x.Publish(It.Is<UserLogoutEvent>(e => e.User == user), default), Times.Once);
        }

        /// <summary>
        /// If user not found we should do nothing
        /// </summary>
        [Fact]
        public async Task Logout_UserNotFound()
        {
            // Arrange
            ApplicationUser user = null;
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync(user);

            // Act
            await _controller.Logout();

            // Assert
            _signInManagerMock.Verify(x => x.SignOutAsync(), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserLogoutEvent>(), default), Times.Never);
        }

        #endregion Logout

        #region Search roles

        /// <summary>
        /// Should retranslate result from search service with 200 status code
        /// </summary>
        [Fact]
        public async Task SearchRoles()
        {
            // Arrange
            var request = _fixture.Create<RoleSearchCriteria>();
            var roleSearchResult = _fixture.Create<RoleSearchResult>();
            _roleSearchServiceMock
                .Setup(x => x.SearchRolesAsync(It.IsAny<RoleSearchCriteria>()))
                .ReturnsAsync(roleSearchResult);

            // Act
            var actual = await _controller.SearchRoles(request);
            var result = actual.ExtractFromOkResult();

            // Assert
            result.Should().BeEquivalentTo(roleSearchResult);
        }

        #endregion Search roles

        #region GetRole

        /// <summary>
        /// Should retranslate result from role manager with 200 status code
        /// </summary>
        [Fact]
        public async Task GetRole()
        {
            // Arrange
            var request = _fixture.Create<string>();
            var role = _fixture.Create<Role>();
            _roleManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync(role);

            // Act
            var actual = await _controller.GetRole(request);
            var result = actual.ExtractFromOkResult();

            // Assert
            result.Should().BeEquivalentTo(role);
        }

        #endregion GetRole

        #region DeleteRoles

        /// <summary>
        /// Should delete only existed roles
        /// </summary>
        [Fact]
        public async Task DeleteRoles()
        {
            // Arrange
            var roleIds = _fixture.CreateMany<string>().ToList();
            var roles = _fixture.CreateMany<Role>(roleIds.Count - 1).ToList();
            // Emulate role with last roleId is not exist
            roles.Add(null);

            var indexer = 0;
            _roleManagerMock
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .Callback<string>((id) => indexer = roleIds.IndexOf(id))
                .ReturnsAsync(() => roles[indexer]);

            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesDelete);

            // Act
            await _controller.DeleteRoles(roleIds.ToArray());

            // Assert
            _roleManagerMock.Verify(x => x.FindByIdAsync(It.IsAny<string>()), Times.Exactly(roleIds.Count));
            _roleManagerMock.Verify(x => x.DeleteAsync(It.IsAny<Role>()), Times.Exactly(roleIds.Count - 1));
        }

        #endregion DeleteRoles

        #region UpdateRole

        /// <summary>
        /// Should find role by id and update role
        /// </summary>
        [Fact]
        public async Task UpdateRole_IdNotNull_RoleExist()
        {
            // Arrange
            var role = _fixture.Create<Role>();
            _roleManagerMock
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .ReturnsAsync(role);
            _roleManagerMock
                .Setup(x => x.UpdateAsync(It.IsAny<Role>()))
                .ReturnsAsync(IdentityResult.Success);

            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            // Act
            await _controller.UpdateRole(role);

            // Assert
            _roleManagerMock.Verify(x => x.FindByIdAsync(It.IsAny<string>()), Times.Once());
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Once());
        }

        /// <summary>
        /// Should not find role by id and create role
        /// </summary>
        [Fact]
        public async Task UpdateRole_IdNotNull_RoleNotExist()
        {
            // Arrange
            var role = _fixture.Create<Role>();
            _roleManagerMock
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .ReturnsAsync((Role)null);
            _roleManagerMock
                .Setup(x => x.CreateAsync(It.IsAny<Role>()))
                .ReturnsAsync(IdentityResult.Success);

            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesCreate);

            // Act
            await _controller.UpdateRole(role);

            // Assert
            _roleManagerMock.Verify(x => x.FindByIdAsync(It.IsAny<string>()), Times.Once());
            _roleManagerMock.Verify(x => x.CreateAsync(It.IsAny<Role>()), Times.Once());
        }

        /// <summary>
        /// Should find role by name and update role
        /// </summary>
        [Fact]
        public async Task UpdateRole_IdNull_RoleExist()
        {
            // Arrange
            var role = _fixture.Create<Role>();
            role.Id = null;

            _roleManagerMock
                .Setup(x => x.RoleExistsAsync(It.IsAny<string>()))
                .ReturnsAsync(true);
            _roleManagerMock
                .Setup(x => x.UpdateAsync(It.IsAny<Role>()))
                .ReturnsAsync(IdentityResult.Success);

            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            // Act
            await _controller.UpdateRole(role);

            // Assert
            _roleManagerMock.Verify(x => x.RoleExistsAsync(It.IsAny<string>()), Times.Once());
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Once());
        }

        /// <summary>
        /// Should not find role by name and create role
        /// </summary>
        [Fact]
        public async Task UpdateRole_IdNull_RoleNotExist()
        {
            // Arrange
            var role = _fixture.Create<Role>();
            role.Id = null;

            _roleManagerMock
                .Setup(x => x.RoleExistsAsync(It.IsAny<string>()))
                .ReturnsAsync(false);
            _roleManagerMock
                .Setup(x => x.CreateAsync(It.IsAny<Role>()))
                .ReturnsAsync(IdentityResult.Success);

            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesCreate);

            // Act
            await _controller.UpdateRole(role);

            // Assert
            _roleManagerMock.Verify(x => x.RoleExistsAsync(It.IsAny<string>()), Times.Once());
            _roleManagerMock.Verify(x => x.CreateAsync(It.IsAny<Role>()), Times.Once());
        }

        #endregion UpdateRole

        #region RequestPasswordReset

        /// <summary>
        /// Should return next available pass request date
        /// </summary>
        [Fact]
        public async Task RequestPasswordReset_UserPasswordResetBeforeTimeLimit()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            user.UserName = "test";
            user.LastPasswordChangeRequestDate = DateTime.UtcNow;
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => n == user.UserName)))
                .ReturnsAsync(user);

            // Act
            var actual = await _controller.RequestPasswordReset(user.UserName);

            // Assert
            var result = actual.ExtractDynamicPropertyFromOkResult<DateTime>("NextRequestAt");
            result.Should().BeAfter(user.LastPasswordChangeRequestDate.Value);
        }

        [Theory]
        [InlineData("https://admin.example.com", "https://admin.example.com/apps/platform/#!/resetpassword/")]
        [InlineData("https://example.com/platform/", "https://example.com/platform/apps/platform/#!/resetpassword/")]
        public async Task RequestPasswordReset_WithConfiguredBaseUrl_BuildsTheLinkFromIt_NotFromTheRequest(string baseUrl, string expectedStart)
        {
            var callbackUrl = await RequestPasswordResetFromForeignHost(new PasswordOptionsExtended { ResetPasswordBaseUrl = baseUrl });

            callbackUrl.Should().StartWith(expectedStart);
            callbackUrl.Should().NotContain("evil.example");
        }

        [Fact]
        public async Task RequestPasswordReset_WithoutConfiguredBaseUrl_BuildsTheLinkFromTheRequest()
        {
            // Unchanged behavior when the base address is not configured: the request host is protected by AllowedHosts or the proxy
            var callbackUrl = await RequestPasswordResetFromForeignHost(new PasswordOptionsExtended());

            callbackUrl.Should().StartWith("https://evil.example/apps/platform/#!/resetpassword/");
        }

        private async Task<string> RequestPasswordResetFromForeignHost(PasswordOptionsExtended passwordOptions)
        {
            var user = _fixture.Create<ApplicationUser>();
            user.UserName = "reset-user";
            user.Email = "reset-user@example.com";
            user.LastPasswordChangeRequestDate = null;
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.IsInRoleAsync(user, It.IsAny<string>())).ReturnsAsync(false);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("reset-token");
            _userManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns([new AdminUIApp { Id = "platform", Url = "/apps/platform/" }]);

            string callbackUrl = null;
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<UserRequestPasswordResetEvent>(), It.IsAny<CancellationToken>()))
                .Callback<UserRequestPasswordResetEvent, CancellationToken>((e, _) => callbackUrl = e.CallbackUrl)
                .Returns(Task.CompletedTask);

            var options = new Mock<IOptions<PasswordOptionsExtended>>();
            options.SetupGet(x => x.Value).Returns(passwordOptions);
            _controller = CreateSecurityController(passwordOptions: options);
            _controller.ControllerContext.HttpContext.Request.Scheme = "https";
            _controller.ControllerContext.HttpContext.Request.Host = new HostString("evil.example");

            await _controller.RequestPasswordReset(user.UserName);

            callbackUrl.Should().NotBeNull();
            return callbackUrl;
        }

        #endregion

        #region ResetPassword

        [Fact]
        public async Task ResetPassword_NoUser_UnsuccessfulSecurityResult()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            user.UserName = "test";

            const string userName = "test";
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => n == user.UserName)))
                .ReturnsAsync(() => null);

            SetCurrentUser(_fixture.Create<ApplicationUser>());

            // Act
            var actual = await _controller.ResetPassword(userName, null);

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task ResetPassword_UserNonEditable_UnsuccessfulSecurityResult()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            user.UserName = "test";
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => n == user.UserName)))
                .ReturnsAsync(user);

            var options = new Mock<IOptions<AuthorizationOptions>>();
            options.SetupGet(x => x.Value)
                .Returns(() =>
                {
                    return new AuthorizationOptions
                    {
                        NonEditableUsers = new[] { user.UserName },
                    };
                });

            _controller = CreateSecurityController(securityOptions: options);

            SetCurrentUser(_fixture.Create<ApplicationUser>());

            // Act
            var actual = await _controller.ResetPassword(user.UserName, null);

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        #endregion

        #region ResetPasswordByToken

        [Fact]
        public async Task ResetPasswordByToken_NoUser_UnsuccessfulSecurityResult()
        {
            // Arrange
            const string userName = "test";
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
                .ReturnsAsync(() => null);

            // Act
            var actual = await _controller.ResetPasswordByToken(userName, null);

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task ResetPasswordByToken_UserNonEditable_UnsuccessfulSecurityResult()
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            user.UserName = "test";
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => n == user.UserName)))
                .ReturnsAsync(user);

            var options = new Mock<IOptions<AuthorizationOptions>>();
            options.SetupGet(x => x.Value)
                .Returns(() =>
                {
                    return new AuthorizationOptions
                    {
                        NonEditableUsers = new[] { user.UserName },
                    };
                });

            _controller = CreateSecurityController(securityOptions: options);

            // Act
            var actual = await _controller.ResetPasswordByToken(user.UserName, null);

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        #endregion

        #region ValidatePasswordResetToken

        /// <summary>
        /// A stale or malformed reset link resolves to no user. That is an ordinary "bad link" case,
        /// so it must answer false rather than pushing the null into VerifyUserTokenAsync, which
        /// throws ArgumentNullException and surfaces as HTTP 500 on an anonymous endpoint.
        /// </summary>
        [Fact]
        public async Task ValidatePasswordResetToken_NoUser_ReturnsFalse()
        {
            // Arrange
            _userManagerMock
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .ReturnsAsync(() => null);

            // Act
            var actual = await _controller.ValidatePasswordResetToken("unknown-user-id",
                new ValidatePasswordResetTokenRequest { Token = "some-token" });

            // Assert
            actual.ExtractFromOkResult().Should().BeFalse();
            _userManagerMock.Verify(x => x.VerifyUserTokenAsync(
                It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task ValidatePasswordResetToken_UserFound_ReturnsTokenVerificationResult(bool isValid)
        {
            // Arrange
            var user = _fixture.Create<ApplicationUser>();
            _userManagerMock
                .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
                .ReturnsAsync(user);
            _userManagerMock
                .Setup(x => x.VerifyUserTokenAsync(user, It.IsAny<string>(), "ResetPassword", "some-token"))
                .ReturnsAsync(isValid);

            // Act
            var actual = await _controller.ValidatePasswordResetToken(user.Id,
                new ValidatePasswordResetTokenRequest { Token = "some-token" });

            // Assert
            actual.ExtractFromOkResult().Should().Be(isValid);
        }

        #endregion

        #region ChangePassword

        [Fact]
        public async Task ChangePassword_NoUser_UnsuccessfulSecurityResult()
        {
            // Arrange
            const string userName = "test";
            _userManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => n == userName)))
                .ReturnsAsync(() => null);

            var options = new Mock<IOptions<AuthorizationOptions>>();
            options.SetupGet(x => x.Value)
                .Returns(() => new AuthorizationOptions
                {
                    NonEditableUsers = Array.Empty<string>(),
                });

            _controller = CreateSecurityController(securityOptions: options);

            SetCurrentUser(_fixture.Create<ApplicationUser>());

            // Act
            var actual = await _controller.ChangePassword(userName, new ChangePasswordRequest { NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task ChangePassword_UserNonEditable_UnsuccessfulSecurityResult()
        {
            // Arrange
            const string userName = "test";

            var options = new Mock<IOptions<AuthorizationOptions>>();
            options.SetupGet(x => x.Value)
                .Returns(() =>
                {
                    return new AuthorizationOptions
                    {
                        NonEditableUsers = new[] { userName },
                    };
                });

            _controller = CreateSecurityController(securityOptions: options);

            SetCurrentUser(_fixture.Create<ApplicationUser>());

            // Act
            var actual = await _controller.ChangePassword(userName, new ChangePasswordRequest { NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
        }

        [Fact]
        public async Task ChangePassword_UserWithoutPassword_AddsPassword()
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-id", UserName = "sso-user" };

            _userManagerMock
                .Setup(x => x.FindByNameAsync(user.UserName))
                .ReturnsAsync(user);

            _userManagerMock
                .Setup(x => x.HasPasswordAsync(user))
                .ReturnsAsync(false);

            _userManagerMock
                .Setup(x => x.AddPasswordAsync(user, "new"))
                .ReturnsAsync(IdentityResult.Success);

            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());

            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "operator" });
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdateCredentials);

            // Act
            var actual = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeTrue();
            _userManagerMock.Verify(x => x.AddPasswordAsync(user, "new"), Times.Once);
            _userManagerMock.Verify(x => x.ChangePasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userManagerMock.Verify(x => x.ResetAccessFailedCountAsync(user), Times.Once);
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public async Task ChangePassword_UserWithPasswordAndNoOldPassword_ReturnsBadRequest(string oldPassword)
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-id", UserName = "user" };

            _userManagerMock
                .Setup(x => x.FindByNameAsync(user.UserName))
                .ReturnsAsync(user);

            _userManagerMock
                .Setup(x => x.HasPasswordAsync(user))
                .ReturnsAsync(true);

            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());

            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "operator" });
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdateCredentials);

            // Act
            var actual = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { OldPassword = oldPassword, NewPassword = "new" });

            // Assert
            var result = actual.Result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<SecurityResult>().Subject;
            result.Errors.Should().ContainSingle().Which.Should().Be("Current password is required.");
            _userManagerMock.Verify(x => x.ChangePasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
        }

        [Fact]
        public async Task ChangePassword_Succeeded_PasswordNotExpired_DoesNotRegisterFailedAttempt()
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-id", UserName = "user", PasswordExpired = false };
            SetupChangePassword(user, IdentityResult.Success);

            // Act
            var actual = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeTrue();
            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userManagerMock.Verify(x => x.ResetAccessFailedCountAsync(user), Times.Once);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once);
        }

        [Fact]
        public async Task ChangePassword_Succeeded_PasswordExpired_ClearsPasswordExpired()
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-id", UserName = "user", PasswordExpired = true };
            SetupChangePassword(user, IdentityResult.Success);

            // Act
            var actual = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeTrue();
            user.PasswordExpired.Should().BeFalse();
            _userManagerMock.Verify(x => x.UpdateAsync(user), Times.Once);
            _userManagerMock.Verify(x => x.ResetAccessFailedCountAsync(user), Times.Once);
            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once);
        }

        [Fact]
        public async Task ChangePassword_Failed_RegistersFailedAttempt()
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-id", UserName = "user", PasswordExpired = true };
            SetupChangePassword(user, IdentityResult.Failed(new IdentityError { Code = "PasswordMismatch" }));

            // Act
            var actual = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { OldPassword = "wrong", NewPassword = "new" });

            // Assert
            var result = actual.ExtractFromOkResult();
            result.Succeeded.Should().BeFalse();
            user.PasswordExpired.Should().BeTrue();
            _userManagerMock.Verify(x => x.AccessFailedAsync(user), Times.Once);
            _userManagerMock.Verify(x => x.ResetAccessFailedCountAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.IsAny<TerminateUserSessionsRequest>()), Times.Never);
        }

        private void SetupChangePassword(ApplicationUser user, IdentityResult changePasswordResult)
        {
            _userManagerMock
                .Setup(x => x.FindByNameAsync(user.UserName))
                .ReturnsAsync(user);

            _userManagerMock
                .Setup(x => x.HasPasswordAsync(user))
                .ReturnsAsync(true);

            _userManagerMock
                .Setup(x => x.ChangePasswordAsync(user, It.IsAny<string>(), "new"))
                .ReturnsAsync(changePasswordResult);

            _userManagerMock
                .Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>()))
                .Returns(user.Id);

            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());

            // The user's own password: another user's is always marked to be changed at the next sign-in
            SetCurrentUser(user);
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
        }

        #endregion

        #region SignInKeys

        [Fact]
        public async Task GetCurrentUserSignInMethods_ReturnsMethodsWithKeysOfCurrentUser()
        {
            // Arrange
            var user = SetCurrentUser(new ApplicationUser { Id = "user-id", UserName = "operator" });
            var signInMethods = new List<SignInMethod> { new() { Name = "Password" } };

            _signInMethodServiceMock
                .Setup(x => x.GetSignInMethodsAsync(user))
                .ReturnsAsync(signInMethods);

            // Act
            var actual = await _controller.GetCurrentUserSignInMethods();

            // Assert
            actual.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(signInMethods);
        }

        [Fact]
        public async Task DeleteSignInKey_CurrentUser_DeletesKeyAndTerminatesSessions()
        {
            // Arrange
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            var user = SetCurrentUser(new ApplicationUser { Id = "user-id", UserName = "operator" });

            _signInMethodServiceMock
                .Setup(x => x.DeleteKeyAsync(user, "Passkey", "key-id"))
                .ReturnsAsync(IdentityResult.Success);

            // Act
            var actual = await _controller.DeleteSignInKey("Passkey", "key-id");

            // Assert
            actual.Should().BeOfType<NoContentResult>();
            _signInMethodServiceMock.Verify(x => x.DeleteKeyAsync(user, "Passkey", "key-id"), Times.Once);
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once);
        }

        [Fact]
        public async Task DeleteSignInKey_UserNonEditable_ReturnsBadRequest()
        {
            // Arrange
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions("admin"));
            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "admin" });

            // Act
            var actual = await _controller.DeleteSignInKey("Password", "password");

            // Assert
            actual.Should().BeOfType<BadRequestObjectResult>();
            _signInMethodServiceMock.Verify(x => x.DeleteKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task RenameSignInKey_UserNonEditable_ReturnsBadRequest()
        {
            // Arrange
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions("admin"));
            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "admin" });

            // Act
            var actual = await _controller.RenameSignInKey("Passkey", "key-id", new SignInKeyRenameRequest { Name = "Laptop" });

            // Assert
            actual.Should().BeOfType<BadRequestObjectResult>();
            _signInMethodServiceMock.Verify(x => x.RenameKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        }

        private static Mock<IOptions<AuthorizationOptions>> CreateSecurityOptions(params string[] nonEditableUsers)
        {
            var options = new Mock<IOptions<AuthorizationOptions>>();

            options
                .SetupGet(x => x.Value)
                .Returns(new AuthorizationOptions { NonEditableUsers = nonEditableUsers });

            return options;
        }

        #endregion

        #region GetCurrentUser

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task GetCurrentUser_ReturnsCanAccessAdminUI_FromThePolicy(bool isAllowed)
        {
            // Arrange
            var user = CreateUserWithPermission("catalog:read");
            SetCurrentUser(user);

            _adminUIAccessPolicyMock
                .Setup(x => x.EvaluateAsync(It.IsAny<AdminUIAccessContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(isAllowed ? AdminUIAccessResult.Allowed() : AdminUIAccessResult.Denied("nope"));

            // Act
            var actual = await _controller.GetCurrentUser();

            // Assert
            var result = actual.Result as Microsoft.AspNetCore.Mvc.OkObjectResult;
            var userDetail = result.Value as UserDetail;
            userDetail.CanAccessAdminUI.Should().Be(isAllowed);
        }

        [Fact]
        public async Task GetCurrentUser_KeepsPermissions_WhenAdminUIAccessIsDenied()
        {
            // Arrange
            var user = CreateUserWithPermission("mymodule:custom-endpoint:access");
            SetCurrentUser(user);

            _adminUIAccessPolicyMock
                .Setup(x => x.EvaluateAsync(It.IsAny<AdminUIAccessContext>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(AdminUIAccessResult.Denied("account type not allowed"));

            // Act
            var actual = await _controller.GetCurrentUser();

            // Assert
            var result = actual.Result as Microsoft.AspNetCore.Mvc.OkObjectResult;
            var userDetail = result.Value as UserDetail;
            userDetail.CanAccessAdminUI.Should().BeFalse();
            // Denying the admin UI must not strip the permissions the user needs for the API.
            userDetail.Permissions.Should().Contain("mymodule:custom-endpoint:access");
        }

        [Fact]
        public async Task GetCurrentUser_PassesTheUsersPermissionsToThePolicy()
        {
            // Arrange
            var user = CreateUserWithPermission("catalog:read");
            SetCurrentUser(user);

            // Act
            await _controller.GetCurrentUser();

            // Assert
            _adminUIAccessPolicyMock.Verify(x => x.EvaluateAsync(
                It.Is<AdminUIAccessContext>(c =>
                    c.User.UserName == user.UserName &&
                    c.Permissions.Contains("catalog:read")),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        private ApplicationUser CreateUserWithPermission(string permission) =>
            new()
            {
                Id = "user-id",
                UserName = "test-user",
                UserType = nameof(UserType.Customer),
                Roles =
                [
                    new Role { Permissions = [new Permission { Name = permission }] }
                ],
            };

        #endregion

        [Theory]
        [InlineData(null, "", "https://admin.example.com/#!/resetpassword/user-reset/token-1")]
        [InlineData("/", "", "https://admin.example.com/#!/resetpassword/user-reset/token-1")]
        [InlineData("/apps/platform/", "", "https://admin.example.com/apps/platform/#!/resetpassword/user-reset/token-1")]
        [InlineData("/apps/platform/", "/vc", "https://admin.example.com/vc/apps/platform/#!/resetpassword/user-reset/token-1")]
        public async Task RequestPasswordReset_LinkOpensTheAngularJsAdminWhereverItIs(string angularJsAdminUrl, string pathBase, string expectedLink)
        {
            // Arrange
            var user = new ApplicationUser { Id = "user-reset", UserName = "reset@test.com", Email = "reset@test.com", UserType = "Manager" };
            _userManagerMock.Setup(x => x.FindByNameAsync("reset@test.com")).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token-1");
            _userManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns(angularJsAdminUrl == null
                ? [new AdminUIApp { Id = "admin-shell", Url = "/", IsRoot = true }]
                : [new AdminUIApp { Id = "platform", Url = angularJsAdminUrl }]);

            UserRequestPasswordResetEvent published = null;
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<UserRequestPasswordResetEvent>(), It.IsAny<CancellationToken>()))
                .Callback((UserRequestPasswordResetEvent e, CancellationToken _) => published = e)
                .Returns(Task.CompletedTask);

            var controller = CreateSecurityController();
            controller.ControllerContext.HttpContext.Request.Scheme = "https";
            controller.ControllerContext.HttpContext.Request.Host = new HostString("admin.example.com");
            controller.ControllerContext.HttpContext.Request.PathBase = pathBase;

            // Act
            await controller.RequestPasswordReset("reset@test.com");

            // Assert
            published.Should().NotBeNull();
            published.CallbackUrl.Should().Be(expectedLink);
        }

        [Fact]
        public async Task RequestPasswordReset_NoAdminUIAtTheRoot_LinkOpensAnInstalledAdminUI()
        {
            // Arrange: RootApp = none, Admin Shell installed (not at the root), no AngularJS admin
            var user = new ApplicationUser { Id = "user-reset", UserName = "reset@test.com", Email = "reset@test.com", UserType = "Manager" };
            _userManagerMock.Setup(x => x.FindByNameAsync("reset@test.com")).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token-1");
            _userManagerMock.Setup(x => x.UpdateAsync(user)).ReturnsAsync(IdentityResult.Success);
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns([new AdminUIApp { Id = "admin-shell", Url = "/apps/admin-shell/" }]);

            UserRequestPasswordResetEvent published = null;
            _eventPublisherMock
                .Setup(x => x.Publish(It.IsAny<UserRequestPasswordResetEvent>(), It.IsAny<CancellationToken>()))
                .Callback((UserRequestPasswordResetEvent e, CancellationToken _) => published = e)
                .Returns(Task.CompletedTask);

            var controller = CreateSecurityController();
            controller.ControllerContext.HttpContext.Request.Scheme = "https";
            controller.ControllerContext.HttpContext.Request.Host = new HostString("admin.example.com");

            // Act
            await controller.RequestPasswordReset("reset@test.com");

            // Assert
            published.CallbackUrl.Should().Be("https://admin.example.com/apps/admin-shell/#!/resetpassword/user-reset/token-1");
        }

        #region API keys

        private readonly ApplicationUser _apiKeyOwner = new() { Id = "owner", UserName = "owner" };
        private readonly ApplicationUser _administrator = new() { Id = "admin-id", UserName = "admin", IsAdministrator = true };

        private void SetupApiKeyUsers(ApplicationUser currentUser)
        {
            SetCurrentUser(currentUser);

            // A key signs in as its owner: giving another user a key needs update:credentials, like setting a password
            if (currentUser?.UserName != null)
            {
                AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdateCredentials);
            }
            _userManagerMock.Setup(x => x.FindByIdAsync(_apiKeyOwner.Id)).ReturnsAsync(_apiKeyOwner);
            _userManagerMock.Setup(x => x.FindByIdAsync(_administrator.Id)).ReturnsAsync(_administrator);
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .ReturnsAsync((UserApiKey[] keys) => keys);
        }

        private static ApplicationUser SecurityManager() => new() { Id = "manager-id", UserName = "manager" };

        [Fact]
        public async Task SaveUserApiKey_NonAdministratorCreatingAnAdministratorsKey_IsForbidden()
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _administrator.Id });

            result.Result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_AdministratorCreatingAnAdministratorsKey_IsSaved()
        {
            SetupApiKeyUsers(new ApplicationUser { Id = "other-admin", UserName = "other-admin", IsAdministrator = true });

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _administrator.Id });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task SaveUserApiKey_ExistingKeySentWithAnotherUserId_IsRefusedAndNotMoved()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1")).ReturnsAsync(new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id });

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "key-1", UserId = _administrator.Id, ApiKey = "" });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_ExistingKeyWithoutUserId_StaysWithItsOwner()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1")).ReturnsAsync(new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id });
            UserApiKey saved = null;
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .Callback((UserApiKey[] keys) => saved = keys[0])
                .ReturnsAsync((UserApiKey[] keys) => keys);

            await _controller.SaveUserApiKey(new UserApiKey { Id = "key-1", IsActive = false });

            saved.UserId.Should().Be(_apiKeyOwner.Id);
            saved.UserName.Should().Be(_apiKeyOwner.UserName);
        }

        [Fact]
        public async Task SaveUserApiKey_UnknownOwner_IsBadRequest()
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = "nobody" });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
        }

        [Fact]
        public async Task RegenerateUserApiKey_NonAdministratorOnAnAdministratorsKey_IsForbidden()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("admin-key")).ReturnsAsync(new UserApiKey { Id = "admin-key", UserId = _administrator.Id });

            var result = await _controller.RegenerateUserApiKey("admin-key", Mock.Of<IApiKeyGenerator>());

            result.Result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task DeleteUserApiKeys_NonAdministratorDeletingAnAdministratorsKey_IsForbiddenAndDeletesNothing()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeysByIdsAsync(It.IsAny<string[]>()))
                .ReturnsAsync([new UserApiKey { Id = "own-key", UserId = _apiKeyOwner.Id }, new UserApiKey { Id = "admin-key", UserId = _administrator.Id }]);

            var result = await _controller.DeleteUserApiKeys(["own-key", "admin-key"]);

            result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.DeleteApiKeysAsync(It.IsAny<string[]>()), Times.Never);
        }

        [Fact]
        public async Task DeleteUserApiKeys_DeletesOnlyKeysThatExist()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeysByIdsAsync(It.IsAny<string[]>()))
                .ReturnsAsync([new UserApiKey { Id = "own-key", UserId = _apiKeyOwner.Id }]);

            await _controller.DeleteUserApiKeys(["own-key", "missing"]);

            _userApiKeyServiceMock.Verify(x => x.DeleteApiKeysAsync(It.Is<string[]>(ids => ids.SequenceEqual(new[] { "own-key" }))), Times.Once);
        }

        [Fact]
        public async Task SaveUserApiKey_NonEditableOwner_IsForbidden()
        {
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions(_apiKeyOwner.UserName));
            SetupApiKeyUsers(new ApplicationUser { Id = "other-admin", UserName = "other-admin", IsAdministrator = true });

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id });

            result.Result.Should().BeOfType<ForbidResult>();
        }

        [Fact]
        public async Task GetUserApiKeys_ShowsTheHintInPlaceOfTheKeyAndKeepsTheHashOnTheServer()
        {
            var stored = new UserApiKey { Id = "key-1", UserId = "owner", ApiKeyHash = "abc123", ApiKeyHint = "vc_A…WXYZ", IsActive = true };
            _userApiKeyServiceMock.Setup(x => x.GetAllUserApiKeysAsync("owner")).ReturnsAsync([stored]);

            var result = await _controller.GetUserApiKeys("owner");

            var key = ((UserApiKey[])((OkObjectResult)result.Result).Value).Single();
            key.ApiKey.Should().Be("vc_A…WXYZ");
            key.ApiKeyHint.Should().Be("vc_A…WXYZ");
            key.ApiKeyHash.Should().BeNull();
            key.IsActive.Should().BeTrue();
            stored.ApiKeyHash.Should().Be("abc123", "the service's instance is cached and must stay as it is");
        }

        [Fact]
        public async Task GetUserApiKeys_KeyNotHashedYet_NeverReturnsItsPlaintext()
        {
            var stored = new UserApiKey { Id = "key-1", UserId = "owner", ApiKey = "0f1e2d3c-4b5a-4968-8776-655443322110", ApiKeyHint = "0f1e…2110" };
            _userApiKeyServiceMock.Setup(x => x.GetAllUserApiKeysAsync("owner")).ReturnsAsync([stored]);

            var result = await _controller.GetUserApiKeys("owner");

            ((UserApiKey[])((OkObjectResult)result.Result).Value).Single().ApiKey.Should().Be("0f1e…2110");
        }

        [Fact]
        public async Task SaveUserApiKey_ReturnsTheKeyTheSaveSet_AndNoHash()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .ReturnsAsync((UserApiKey[] keys) =>
                {
                    keys[0].ApiKey = "vc_generated-key-value";
                    keys[0].ApiKeyHash = "hash";
                    keys[0].ApiKeyHint = "vc_g…alue";
                    return keys;
                });

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = "owner" });

            var key = ((UserApiKey[])((OkObjectResult)result.Result).Value).Single();
            key.ApiKey.Should().Be("vc_generated-key-value");
            key.ApiKeyHash.Should().BeNull();
        }

        [Fact]
        public async Task SaveUserApiKey_KeyKept_ReturnsTheHint()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1"))
                .ReturnsAsync(new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id, ApiKeyHash = "hash", ApiKeyHint = "vc_A…WXYZ" });
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .ReturnsAsync((UserApiKey[] keys) =>
                {
                    keys[0].ApiKey = null;
                    keys[0].ApiKeyHash = "hash";
                    keys[0].ApiKeyHint = "vc_A…WXYZ";
                    return keys;
                });

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "key-1", UserId = "owner", ApiKey = "vc_A…WXYZ", IsActive = false });

            ((UserApiKey[])((OkObjectResult)result.Result).Value).Single().ApiKey.Should().Be("vc_A…WXYZ");
        }

        [Theory]
        [InlineData("vc_Z…0000", "*looks masked*")]
        [InlineData("short-key", "*32 to 128 characters*")]
        [InlineData("0123456789abcdef0123456789abcde", "*32 to 128 characters*")]
        [InlineData("vc_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcd", "*32 to 128 characters*")]
        [InlineData("vc_a key with spaces inside-0123456789abcdef", "*visible ASCII*")]
        [InlineData("vc_ключ-0123456789abcdefghijklmnop", "*visible ASCII*")]
        [InlineData("vc_tab	inside-0123456789abcdefghijklmnop", "*visible ASCII*")]
        public async Task SaveUserApiKey_MaskedOrShortValue_IsBadRequestAndNotSaved(string sentValue, string expectedMessage)
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1"))
                .ReturnsAsync(new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id, ApiKeyHash = "hash", ApiKeyHint = "vc_A…WXYZ" });

            var existing = await _controller.SaveUserApiKey(new UserApiKey { Id = "key-1", ApiKey = sentValue });
            var created = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = sentValue });

            var problem = existing.Result.Should().BeOfType<BadRequestObjectResult>().Subject.Value.Should().BeOfType<ApiKeyProblemDetails>().Subject;
            problem.Status.Should().Be(StatusCodes.Status400BadRequest);
            problem.Detail.Should().Match(expectedMessage);
            problem.Message.Should().Be(problem.Detail);
            created.Result.Should().BeOfType<BadRequestObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Theory]
        [InlineData("0f1e2d3c-4b5a-4968-8776-655443322110")]
        [InlineData("vc_client-chosen-key-0123456789abcdef")]
        public async Task SaveUserApiKey_ClientChosenKeyOf32OrMore_IsSaved(string sentValue)
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = sentValue });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task SaveUserApiKey_ShortKeyFromBeforeHashingSentBackAsIs_IsKept()
        {
            // Older admin UIs hold the plaintext of keys that are not hashed yet and send it back on every save.
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("legacy"))
                .ReturnsAsync(new UserApiKey { Id = "legacy", UserId = _apiKeyOwner.Id, ApiKey = "old-short-key", ApiKeyHint = "…" });

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "legacy", ApiKey = "old-short-key", IsActive = false });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task SaveUserApiKey_ValueWithSurroundingSpaces_IsSavedTrimmed()
        {
            // HTTP trims header values, so the key is stored as a client will send it in the api_key header.
            SetupApiKeyUsers(SecurityManager());
            UserApiKey saved = null;
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .Callback((UserApiKey[] keys) => saved = keys[0])
                .ReturnsAsync((UserApiKey[] keys) => keys);

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = "  vc_client-chosen-key-0123456789abcdef \t" });

            result.Result.Should().BeOfType<OkObjectResult>();
            saved.ApiKey.Should().Be("vc_client-chosen-key-0123456789abcdef");
        }

        [Fact]
        public async Task SaveUserApiKey_ValueShorterThan32OnceTrimmed_IsBadRequest()
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = "short-key" + new string(' ', 30) });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_ValueThatIsAlreadyAKey_IsBadRequestWithAGenericMessage()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .ThrowsAsync(new ApiKeyConflictException());

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = "vc_someone-elses-key-0123456789abcdef" });

            var badRequest = result.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
            badRequest.Value.Should().BeOfType<ApiKeyProblemDetails>().Which.Detail.Should().Be(ApiKeyConflictException.DefaultMessage);
        }

        [Fact]
        public async Task SaveUserApiKey_HashAndHintInTheBody_AreNotPassedToTheService()
        {
            SetupApiKeyUsers(SecurityManager());
            UserApiKey saved = null;
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .Callback((UserApiKey[] keys) => saved = keys[0])
                .ReturnsAsync((UserApiKey[] keys) => keys);

            await _controller.SaveUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKeyHash = "a-hash-of-my-choosing", ApiKeyHint = new string('h', 40) });

            saved.ApiKeyHash.Should().BeNull("a hash from the body would set a key no check has seen");
            saved.ApiKeyHint.Should().BeNull();
        }

        [Fact]
        public async Task UpdateUserApiKey_AppliesTheSameChecksAsPost()
        {
            SetupApiKeyUsers(SecurityManager());

            var forbidden = await _controller.UpdateUserApiKey(new UserApiKey { UserId = _administrator.Id });
            var refused = await _controller.UpdateUserApiKey(new UserApiKey { UserId = _apiKeyOwner.Id, ApiKey = "short-key" });

            forbidden.Result.Should().BeOfType<ForbidResult>();
            refused.Result.Should().BeOfType<BadRequestObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task RegenerateUserApiKey_NonEditableOwner_IsForbidden()
        {
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions(_apiKeyOwner.UserName));
            SetupApiKeyUsers(new ApplicationUser { Id = "other-admin", UserName = "other-admin", IsAdministrator = true });
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1")).ReturnsAsync(new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id });

            var result = await _controller.RegenerateUserApiKey("key-1", Mock.Of<IApiKeyGenerator>());

            result.Result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task DeleteUserApiKeys_NonEditableOwner_IsForbiddenAndDeletesNothing()
        {
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions(_apiKeyOwner.UserName));
            SetupApiKeyUsers(new ApplicationUser { Id = "other-admin", UserName = "other-admin", IsAdministrator = true });
            _userApiKeyServiceMock.Setup(x => x.GetApiKeysByIdsAsync(It.IsAny<string[]>()))
                .ReturnsAsync([new UserApiKey { Id = "key-1", UserId = _apiKeyOwner.Id }]);

            var result = await _controller.DeleteUserApiKeys(["key-1"]);

            result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.DeleteApiKeysAsync(It.IsAny<string[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_NullBody_IsBadRequest()
        {
            var result = await _controller.SaveUserApiKey(null);

            result.Result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<ApiKeyProblemDetails>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task RegenerateUserApiKey_SavesANewGeneratedValueAndReturnsIt()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-1"))
                .ReturnsAsync(new UserApiKey { Id = "key-1", UserId = "owner", UserName = "owner", IsActive = true, ApiKeyHash = "old" });
            UserApiKey saved = null;
            string sentHash = "unset";
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .Callback((UserApiKey[] keys) => { saved = keys[0]; sentHash = keys[0].ApiKeyHash; })
                .ReturnsAsync((UserApiKey[] keys) =>
                {
                    keys[0].ApiKeyHash = "new";
                    return keys;
                });
            var generator = new Mock<IApiKeyGenerator>();
            generator.Setup(x => x.Generate()).Returns("vc_regenerated-value");

            var result = await _controller.RegenerateUserApiKey("key-1", generator.Object);

            saved.Id.Should().Be("key-1");
            saved.ApiKey.Should().Be("vc_regenerated-value");
            sentHash.Should().BeNull("the old hash must not be sent back as the one to keep");
            ((UserApiKey)((OkObjectResult)result.Result).Value).ApiKey.Should().Be("vc_regenerated-value");
        }

        [Theory]
        [InlineData(129)]
        [InlineData(500)]
        public async Task SaveUserApiKey_IdLongerThan128_IsBadRequestWithoutALookup(int length)
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = new string('k', length), UserId = _apiKeyOwner.Id });

            result.Result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<ApiKeyProblemDetails>()
                .Which.Detail.Should().Contain("1 to 128 characters");
            _userApiKeyServiceMock.Verify(x => x.GetApiKeyByIdAsync(It.IsAny<string>()), Times.Never);
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_BlankId_IsBadRequest()
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "   ", UserId = _apiKeyOwner.Id });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task SaveUserApiKey_EmptyId_CreatesANewKey()
        {
            SetupApiKeyUsers(SecurityManager());
            UserApiKey saved = null;
            _userApiKeyServiceMock
                .Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()))
                .Callback((UserApiKey[] keys) => saved = keys[0])
                .ReturnsAsync((UserApiKey[] keys) => keys);

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "", UserId = _apiKeyOwner.Id });

            result.Result.Should().BeOfType<OkObjectResult>();
            saved.Id.Should().BeNull("the platform assigns the id of a new key");
        }

        [Fact]
        public async Task SaveUserApiKey_KeyDeletedMeanwhile_IsNotFoundAndNotCreatedAgain()
        {
            // A key still open in an admin UI after another session deleted it: the UI sends its id and its hint back.
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.SaveUserApiKey(new UserApiKey { Id = "deleted-key", UserId = _apiKeyOwner.Id, ApiKey = "vc_A…WXYZ", IsActive = false });

            result.Result.Should().BeOfType<NotFoundObjectResult>().Which.Value.Should().BeOfType<ApiKeyProblemDetails>()
                .Which.Detail.Should().Contain("not found");
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        [Fact]
        public async Task RegenerateUserApiKey_IdLongerThan128_IsNotFoundWithoutALookup()
        {
            SetupApiKeyUsers(SecurityManager());

            var result = await _controller.RegenerateUserApiKey(new string('k', 129), Mock.Of<IApiKeyGenerator>());

            result.Result.Should().BeOfType<NotFoundObjectResult>();
            _userApiKeyServiceMock.Verify(x => x.GetApiKeyByIdAsync(It.IsAny<string>()), Times.Never);
        }

        [Fact]
        public async Task DeleteUserApiKeys_KeyWhoseOwnerNoLongerExists_IsDeleted()
        {
            SetupApiKeyUsers(SecurityManager());
            _userApiKeyServiceMock.Setup(x => x.GetApiKeysByIdsAsync(It.IsAny<string[]>()))
                .ReturnsAsync([new UserApiKey { Id = "orphan-key", UserId = "deleted-user" }]);

            var result = await _controller.DeleteUserApiKeys(["orphan-key"]);

            result.Should().BeOfType<OkResult>();
            _userApiKeyServiceMock.Verify(x => x.DeleteApiKeysAsync(It.Is<string[]>(ids => ids.SequenceEqual(new[] { "orphan-key" }))), Times.Once);
        }

        [Fact]
        public async Task DeleteUserApiKeys_IdsNoKeyCanHave_AreSkippedWithoutALookup()
        {
            SetupApiKeyUsers(SecurityManager());
            string[] lookedUp = null;
            _userApiKeyServiceMock.Setup(x => x.GetApiKeysByIdsAsync(It.IsAny<string[]>()))
                .Callback((string[] ids) => lookedUp = ids)
                .ReturnsAsync([]);

            await _controller.DeleteUserApiKeys(["own-key", new string('k', 129), " "]);

            lookedUp.Should().Equal("own-key");
        }

        [Fact]
        public void ApiKeyProblemDetails_Json_HasTheSchemaFieldsAndNoExtensionsProperty()
        {
            var json = Newtonsoft.Json.Linq.JObject.FromObject(new ApiKeyProblemDetails
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Title = "The API key request is not valid.",
                Status = 400,
                Detail = "detail text",
                Instance = "/api/platform/security/users/apikeys",
                Message = "detail text",
            }, Newtonsoft.Json.JsonSerializer.Create(new Newtonsoft.Json.JsonSerializerSettings
            {
                ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            }));

            json.Properties().Select(p => p.Name).Should().BeEquivalentTo("type", "title", "status", "detail", "instance", "message");
        }

        [Fact]
        public async Task RegenerateUserApiKey_UnknownKey_IsNotFound()
        {
            var result = await _controller.RegenerateUserApiKey("missing", Mock.Of<IApiKeyGenerator>());

            result.Result.Should().BeOfType<NotFoundObjectResult>().Which.Value.Should().BeOfType<ApiKeyProblemDetails>();
        }

        #endregion

        #region User access changes (roles, account type, administrators)

        private static string ScopedRoleAssignment(params (string Type, string Scope)[] scopes)
        {
            var json = string.Join(",", scopes.Select(x => $"{{\"Type\":\"{x.Type}\",\"Scope\":\"{x.Scope}\"}}"));
            return $"{PlatformConstants.Security.Permissions.SecurityUpdateRole}|[{json}]";
        }

        private ApplicationUser SetupStoredUser(string userType = "Manager", bool isAdministrator = false, params string[] roleNames)
        {
            var stored = new ApplicationUser
            {
                Id = Guid.NewGuid().ToString(),
                UserName = "target-" + Guid.NewGuid().ToString("N")[..8],
                Email = "target@example.com",
                UserType = userType,
                IsAdministrator = isAdministrator,
            };

            _userManagerMock.Setup(x => x.FindByIdAsync(stored.Id)).ReturnsAsync(stored);
            _userManagerMock.Setup(x => x.FindByNameAsync(stored.UserName)).ReturnsAsync(stored);
            _userManagerMock.Setup(x => x.GetRolesAsync(stored)).ReturnsAsync(roleNames.ToList());
            _userManagerMock.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);

            return stored;
        }

        private static ApplicationUser Request(ApplicationUser stored, string userType = null, bool? isAdministrator = null, params string[] roleNames)
        {
            return new ApplicationUser
            {
                Id = stored.Id,
                UserName = stored.UserName,
                Email = stored.Email,
                UserType = userType ?? stored.UserType,
                IsAdministrator = isAdministrator ?? stored.IsAdministrator,
                Roles = roleNames?.Select(x => new Role { Name = x }).ToList(),
            };
        }

        private static void ShouldBeForbidden(IActionResult result, string expectedText)
        {
            var objectResult = result.Should().BeOfType<ObjectResult>().Subject;
            objectResult.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            objectResult.Value.Should().BeOfType<SecurityResult>().Which.Errors.Should().Contain(x => x.Contains(expectedText));
        }

        /// <summary>
        /// Makes the controller check a user update with a security change authorizer that allows everything and keeps the
        /// change it was asked about.
        /// </summary>
        private Func<UserSecurityChange> CaptureSecurityChange()
        {
            UserSecurityChange captured = null;
            var authorizer = new Mock<IUserSecurityChangeAuthorizer>();
            authorizer
                .Setup(x => x.GetDenialReasons(It.IsAny<ClaimsPrincipal>(), It.IsAny<UserSecurityChange>()))
                .Callback((ClaimsPrincipal _, UserSecurityChange change) => captured = change)
                .Returns([]);
            var management = new Mock<IUserAccountManagementAuthorizer>();
            management
                .Setup(x => x.GetDenialReasons(It.IsAny<ClaimsPrincipal>(), It.IsAny<ApplicationUser>(), It.IsAny<IList<Role>>()))
                .Returns([]);

            _controller = CreateSecurityController(securityChangeAuthorizer: authorizer.Object, accountManagementAuthorizer: management.Object);
            return () => captured;
        }

        [Fact]
        public async Task UpdateUser_SameRoles_IsNoRoleChange()
        {
            var change = CaptureSecurityChange();
            var stored = SetupStoredUser("Manager", false, "Operator");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, roleNames: "Operator"));

            result.Result.Should().BeOfType<OkObjectResult>();
            change().AddedRoles.Should().BeEmpty();
            change().RemovedRoles.Should().BeEmpty();
        }

        [Fact]
        public async Task UpdateUser_RolesNull_IsNoRoleChange()
        {
            var change = CaptureSecurityChange();
            var stored = SetupStoredUser("Manager", false, "Operator", "Store admin");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var request = Request(stored);
            request.Roles = null;

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
            change().AddedRoles.Should().BeEmpty();
            change().RemovedRoles.Should().BeEmpty("Roles = null keeps the stored roles");
        }

        [Fact]
        public async Task UpdateUser_AddRole_WithoutPermission_IsForbiddenAndNotSaved()
        {
            var stored = SetupStoredUser("Manager", false, "Operator");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, roleNames: ["Operator", "Store admin"]));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateRole);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_RemoveRole_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", false, "Operator", "Store admin");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, roleNames: "Operator"));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateRole);
        }

        [Fact]
        public async Task UpdateUser_RoleInScope_IsSaved()
        {
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.Update(Request(stored, roleNames: "Operator"));

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Once());
        }

        [Fact]
        public async Task UpdateUser_RoleOutOfScope_IsForbidden()
        {
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.Update(Request(stored, roleNames: "Store admin"));

            ShouldBeForbidden(result.Result, "Store admin");
        }

        [Fact]
        public async Task UpdateUser_AccountTypeOutOfScope_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.Update(Request(stored, roleNames: "Operator"));

            ShouldBeForbidden(result.Result, "Operator");
        }

        [Fact]
        public async Task UpdateUser_AccountTypeChange_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, userType: "Manager", roleNames: []));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAccountType);
        }

        [Fact]
        public async Task UpdateUser_AccountTypeChange_WithPermission_IsSaved()
        {
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, PlatformConstants.Security.Permissions.SecurityUpdateAccountType);

            var result = await _controller.Update(Request(stored, userType: "Manager", roleNames: []));

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        // Review 4: Manager roles for Manager accounts and Customer roles for Customer accounts must not let a Manager role
        // stay with a user whose account type becomes Customer
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UpdateUser_AccountTypeChange_KeptRoleNotAllowedForTheNewType_IsForbiddenAndNotSaved(bool rolesNull)
        {
            var stored = SetupStoredUser("Manager", false, "Operator");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                PlatformConstants.Security.Permissions.SecurityUpdateAccountType,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager")),
                ScopedRoleAssignment((nameof(RoleScope), "Catalog viewer"), (nameof(AccountTypeScope), "Customer")));

            var request = Request(stored, userType: "Customer", roleNames: "Operator");
            if (rolesNull)
            {
                request.Roles = null;
            }

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, "Operator");
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_AccountTypeChange_KeptRoleAllowedForBothTypes_IsSaved()
        {
            var stored = SetupStoredUser("Manager", false, "Operator");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                PlatformConstants.Security.Permissions.SecurityUpdateAccountType,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.Update(Request(stored, userType: "Customer", roleNames: "Operator"));

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task UpdateUser_KeptRoles_AreTheStoredRolesTheUserKeeps()
        {
            var change = CaptureSecurityChange();
            var stored = SetupStoredUser("Manager", false, "Operator", "Store admin");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            await _controller.Update(Request(stored, roleNames: ["operator", "Catalog viewer"]));
            change().KeptRoles.Select(x => x.Name).Should().BeEquivalentTo("Operator");

            var request = Request(stored);
            request.Roles = null;
            await _controller.Update(request);
            change().KeptRoles.Select(x => x.Name).Should().BeEquivalentTo("Operator", "Store admin");
        }

        [Fact]
        public async Task UpdateUser_GrantAdministrator_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, isAdministrator: true, roleNames: []));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public async Task UpdateUser_AdministratorAccount_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, roleNames: []));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public async Task UpdateUser_UnknownUser_ReturnsUserNotFound()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(new ApplicationUser { Id = "missing", UserName = "missing" });

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SecurityResult>().Which.Succeeded.Should().BeFalse();
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_WithRoleOutOfScope_IsForbiddenAndNotCreated()
        {
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityCreate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Customer", Roles = [new Role { Name = "Store admin" }] });

            ShouldBeForbidden(result.Result, "Store admin");
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_AsAdministrator_WithoutPermission_IsForbidden()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-admin", IsAdministrator = true });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public async Task CreateUser_OfTheDefaultAccountType_NeedsOnlySecurityCreate()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Customer" });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task CreateUser_WithoutAccountType_GetsTheDefaultOne()
        {
            ApplicationUser created = null;
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                .Callback((ApplicationUser user) => created = user)
                .ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user" });

            result.Result.Should().BeOfType<OkObjectResult>();
            created.UserType.Should().Be(PlatformConstants.Settings.Security.DefaultAccountType.DefaultValue as string);
        }

        // QA: platform:security:create alone created users of any account type
        [Fact]
        public async Task CreateUser_OfAnotherAccountType_WithOnlySecurityCreate_IsForbiddenAndNotCreated()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Manager" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAccountType);
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_OfAnAccountTypeInTheRoleScope_IsCreated()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityCreate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager")));

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Manager" });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        // Role memberships come from Roles only
        [Fact]
        public async Task CreateUser_WithUserRoles_DoesNotPassThemToTheUserManager()
        {
            var created = CaptureCreatedUser();
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser
            {
                UserName = "new-user",
                UserRoles = [new IdentityUserRole<string> { RoleId = "escalation-target" }],
            });

            result.Result.Should().BeOfType<OkObjectResult>();
            created().UserRoles.Should().BeNull();
        }

        [Fact]
        public async Task CreateUser_WithPasswordHashAndStamps_DoesNotKeepThem()
        {
            var created = CaptureCreatedUser();
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser
            {
                UserName = "new-user",
                PasswordHash = "AQAAAAIAAYagAAAAEchosenhash",
                SecurityStamp = "chosen-security-stamp",
                ConcurrencyStamp = "chosen-concurrency-stamp",
            });

            result.Result.Should().BeOfType<OkObjectResult>();
            created().PasswordHash.Should().BeNull();
            created().SecurityStamp.Should().BeNull();
            created().ConcurrencyStamp.Should().NotBe("chosen-concurrency-stamp");
        }

        [Fact]
        public async Task CreateUser_WithPasswordAndPasswordHash_SetsOnlyThePassword()
        {
            ApplicationUser created = null;
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()))
                .Callback((ApplicationUser user, string _) => created = user)
                .ReturnsAsync(IdentityResult.Success);
            // a password for a new account also needs update:credentials (VCST-7360)
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate, Credentials);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", Password = "Password1!", PasswordHash = "chosen-hash" });

            result.Result.Should().BeOfType<OkObjectResult>();
            created.PasswordHash.Should().BeNull();
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>(), "Password1!"), Times.Once());
        }

        [Fact]
        public async Task CreateUser_WithExternalLogins_NotAnAdministrator_IsForbiddenAndNotCreated()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser
            {
                UserName = "new-user",
                Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "someone-else" }],
            });

            ShouldBeForbidden(result.Result, "external logins");
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_WithExternalLogins_AsAdministrator_KeepsThem()
        {
            var created = CaptureCreatedUser();
            SetCurrentUser(new ApplicationUser { UserName = "admin", IsAdministrator = true });

            var result = await _controller.Create(new ApplicationUser
            {
                UserName = "new-user",
                Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "new-user-key" }],
            });

            result.Result.Should().BeOfType<OkObjectResult>();
            created().Logins.Should().ContainSingle(x => x.ProviderKey == "new-user-key");
        }

        [Fact]
        public async Task CreateUser_WithEmptyExternalLogins_NeedsOnlySecurityCreate()
        {
            CaptureCreatedUser();
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", Logins = [] });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        private Func<ApplicationUser> CaptureCreatedUser()
        {
            ApplicationUser created = null;
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                .Callback((ApplicationUser user) => created = user)
                .ReturnsAsync(IdentityResult.Success);
            return () => created;
        }

        private void SetupStoredRole(string name, params string[] permissionNames)
        {
            _roleManagerMock
                .Setup(x => x.FindByNameAsync(It.Is<string>(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))))
                .ReturnsAsync(new Role { Name = name, Permissions = permissionNames.Select(x => new Permission { Name = x }).ToList() });
        }

        // QA: a support user with unscoped update:role gave itself a role carrying update:administrator
        [Fact]
        public async Task UpdateUser_AssignARoleWithAPermissionTheCallerLacks_IsForbiddenAndNotSaved()
        {
            SetupStoredRole("Admin keeper", PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, PlatformConstants.Security.Permissions.SecurityUpdateRole);

            // The request sends the role without permissions: the stored ones count
            var result = await _controller.Update(Request(stored, roleNames: "Admin keeper"));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_AnAccountWithARoleWithAPermissionTheCallerLacks_IsForbidden()
        {
            SetupStoredRole("Role editor", PlatformConstants.Security.Permissions.SecurityRolesUpdate);
            var stored = SetupStoredUser("Customer", false, "Role editor");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, PlatformConstants.Security.Permissions.SecurityUpdateRole);

            var request = Request(stored);
            request.Email = "taken-over@example.com";
            request.Roles = null;
            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityRolesUpdate);
        }

        [Fact]
        public async Task UpdateUser_AssignARoleWithPermissionsTheCallerHas_IsSaved()
        {
            SetupStoredRole("Helpdesk", PlatformConstants.Security.Permissions.SecurityUpdate, "order:read");
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, PlatformConstants.Security.Permissions.SecurityUpdateRole);

            var result = await _controller.Update(Request(stored, roleNames: "Helpdesk"));

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task GetUserAccountOptions_ListsTheValuesAndTheAccountTypesTheCallerMayCreate()
        {
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityQuery,
                PlatformConstants.Security.Permissions.SecurityCreate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager")));

            var result = await _controller.GetUserAccountOptions();

            var options = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserAccountOptions>().Subject;
            options.AccountTypes.Select(x => x.Key).Should().Contain(["Customer", "Manager"]);
            options.AccountTypes.Should().OnlyContain(x => x.Key == x.Value, "without a language the names are the values");
            options.DefaultAccountType.Should().Be("Customer");
            options.CreatableAccountTypes.Should().Equal("Manager");
            options.DefaultAccountStatus.Should().Be("New");
            options.AccountStatuses.Select(x => x.Key).Should().Contain("Approved");
        }

        [Fact]
        public async Task GetUserAccountOptions_WithOnlySecurityCreate_OnlyTheDefaultAccountTypeIsCreatable()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery, PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.GetUserAccountOptions();

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserAccountOptions>()
                .Which.CreatableAccountTypes.Should().Equal("Customer");
        }

        [Fact]
        public async Task UpdateRole_WithSecurityUpdateOnly_IsForbidden()
        {
            var role = _fixture.Create<Role>();
            _roleManagerMock.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(role);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.UpdateRole(role);

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityRolesUpdate);
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Never());
        }

        [Fact]
        public async Task DeleteRoles_WithSecurityDeleteOnly_IsForbidden()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityDelete);

            var result = await _controller.DeleteRoles(["role-1"]);

            ShouldBeForbidden(result, PlatformConstants.Security.Permissions.SecurityRolesDelete);
            _roleManagerMock.Verify(x => x.DeleteAsync(It.IsAny<Role>()), Times.Never());
        }

        [Fact]
        public async Task LockUser_Administrator_WithoutPermission_IsForbidden()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            // Act
            var result = await _controller.LockUser(stored.Id);

            // Assert
            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userLockoutServiceMock.Verify(x => x.LockAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task LockUser_RegularUser_WithSecurityUpdate_IsAllowed()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            // Act
            var result = await _controller.LockUser(stored.Id);

            // Assert
            result.Result.Should().BeOfType<OkObjectResult>();
            _userLockoutServiceMock.Verify(x => x.LockAsync(stored), Times.Once());
        }

        [Fact]
        public async Task LockUser_LockingFails_ReturnsFailedResult()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            _userLockoutServiceMock
                .Setup(x => x.LockAsync(stored))
                .ReturnsAsync(IdentityResult.Failed(CommonErrorDescriber.SessionsNotTerminated()));

            // Act
            var result = await _controller.LockUser(stored.Id);

            // Assert
            var security = result.Result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<SecurityResult>().Subject;
            security.Succeeded.Should().BeFalse();
            security.Errors.Should().Contain(CommonErrorDescriber.SessionsNotTerminated().Description);
        }

        [Fact]
        public async Task UnlockUser_RegularUser_WithSecurityUpdate_UnlocksThroughLockoutService()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            // Act
            var result = await _controller.UnlockUser(stored.Id);

            // Assert
            result.Result.Should().BeOfType<OkObjectResult>();
            _userLockoutServiceMock.Verify(x => x.UnlockAsync(stored), Times.Once());
            _userSessionsServiceMock.Verify(x => x.TerminateAllUserSessions(It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task DeleteUsers_IncludingAdministrator_WithoutPermission_DeletesNobody()
        {
            var regular = SetupStoredUser("Manager", false);
            var admin = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityDelete);

            var result = await _controller.Delete([regular.UserName, admin.UserName]);

            ShouldBeForbidden(result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userManagerMock.Verify(x => x.DeleteAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task GetUserById_NeverReturnsPasswordHashOrSecurityStamp()
        {
            var stored = SetupStoredUser("Manager", false);
            stored.PasswordHash = "hash";
            stored.SecurityStamp = "stamp";

            var result = await _controller.GetUserById(stored.Id);

            var user = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<ApplicationUser>().Subject;
            user.PasswordHash.Should().BeNull();
            user.SecurityStamp.Should().BeNull();
            stored.PasswordHash.Should().Be("hash", "the stored (cached) user must not be changed");
        }

        [Fact]
        public async Task UpdateUser_KeepsStoredPasswordHashAndSecurityStamp()
        {
            var stored = SetupStoredUser("Manager", false);
            stored.PasswordHash = "hash";
            stored.SecurityStamp = "stamp";
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var request = Request(stored, roleNames: []);
            request.PasswordHash = "attacker-hash";
            request.SecurityStamp = "attacker-stamp";

            await _controller.Update(request);

            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.PasswordHash == "hash" && u.SecurityStamp == "stamp")), Times.Once());
        }

        [Fact]
        public async Task UpdateUser_RoleNameInAnotherCase_IsNoRoleChange()
        {
            // "store admin" for a stored "Store admin" is the same role, as CustomUserManager applies it
            var change = CaptureSecurityChange();
            var stored = SetupStoredUser("Customer", false, "Store admin");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored, roleNames: "store admin"));

            result.Result.Should().BeOfType<OkObjectResult>();
            change().AddedRoles.Should().BeEmpty();
            change().RemovedRoles.Should().BeEmpty();
        }

        private void SetupRoleSearch(params Role[] roles)
        {
            _roleSearchServiceMock
                .Setup(x => x.SearchRolesAsync(It.IsAny<RoleSearchCriteria>()))
                .ReturnsAsync(new RoleSearchResult { TotalCount = roles.Length, Results = roles.Select(x => new Role { Id = x.Id, Name = x.Name }).ToList() });
            foreach (var role in roles)
            {
                _roleManagerMock
                    .Setup(x => x.FindByNameAsync(It.Is<string>(n => string.Equals(n, role.Name, StringComparison.OrdinalIgnoreCase))))
                    .ReturnsAsync(role);
            }
        }

        private static Role StoredRole(string name, params string[] permissionNames)
        {
            return new Role { Id = name, Name = name, Permissions = permissionNames.Select(x => new Permission { Name = x }).ToList() };
        }

        // Review: the role lists offered roles the save then refused, because role search returns roles without permissions
        [Fact]
        public async Task GetUserManagementOptions_OffersOnlyRolesTheCallerMayAssign()
        {
            SetupRoleSearch(
                StoredRole("Operator", "order:read"),
                StoredRole("Admin keeper", PlatformConstants.Security.Permissions.SecurityUpdateAdministrator),
                StoredRole("Store admin", "store:update"));
            var stored = SetupStoredUser("Customer", false, "Operator");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityQuery,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(RoleScope), "Admin keeper"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.GetUserManagementOptions(stored.Id);

            var options = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserManagementOptions>().Subject;
            options.CanManage.Should().BeTrue();
            options.AssignableRoleNames.Should().Equal("Operator");
        }

        [Fact]
        public async Task GetUserManagementOptions_ForAnotherAccountType_UsesBothTypes()
        {
            SetupRoleSearch(StoredRole("Operator"));
            var stored = SetupStoredUser("Customer", false);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityQuery,
                ScopedRoleAssignment((nameof(AccountTypeScope), "Customer")));

            var sameType = await _controller.GetUserManagementOptions(stored.Id);
            var changedType = await _controller.GetUserManagementOptions(stored.Id, "Manager");

            ((UserManagementOptions)((OkObjectResult)sameType.Result).Value).AssignableRoleNames.Should().Equal("Operator");
            ((UserManagementOptions)((OkObjectResult)changedType.Result).Value).AssignableRoleNames.Should().BeEmpty();
        }

        [Fact]
        public async Task GetUserManagementOptions_AnAccountTheCallerMayNotManage_SaysWhy()
        {
            SetupRoleSearch(StoredRole("Operator"), StoredRole("Store admin"));
            var stored = SetupStoredUser("Customer", false, "Store admin");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityQuery,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.GetUserManagementOptions(stored.Id);

            var options = (UserManagementOptions)((OkObjectResult)result.Result).Value;
            options.CanManage.Should().BeFalse();
            options.ManagementDenialReasons.Should().ContainSingle().Which.Should().Contain("Store admin");
        }

        [Fact]
        public async Task GetUserManagementOptions_NewUser_ForTheGivenAccountType()
        {
            SetupRoleSearch(StoredRole("Operator"));
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityQuery,
                ScopedRoleAssignment((nameof(AccountTypeScope), "Customer")));

            var customer = (UserManagementOptions)((OkObjectResult)(await _controller.GetUserManagementOptions(accountType: "Customer")).Result).Value;
            var manager = (UserManagementOptions)((OkObjectResult)(await _controller.GetUserManagementOptions(accountType: "Manager")).Result).Value;

            customer.CanManage.Should().BeTrue();
            customer.AssignableRoleNames.Should().Equal("Operator");
            manager.AssignableRoleNames.Should().BeEmpty();
        }

        [Fact]
        public async Task GetUserManagementOptions_WithoutRoles_OnlySaysWhetherTheAccountMayBeManaged()
        {
            var stored = SetupStoredUser("Customer", false, "Store admin");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery, ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.GetUserManagementOptions(stored.Id, includeRoles: false);

            var options = (UserManagementOptions)((OkObjectResult)result.Result).Value;
            options.CanManage.Should().BeFalse();
            options.AssignableRoleNames.Should().BeEmpty();
            _roleSearchServiceMock.Verify(x => x.SearchRolesAsync(It.IsAny<RoleSearchCriteria>()), Times.Never());
        }

        // QA round 2, N-1
        [Fact]
        public async Task UpdateRole_RoleEditorGivesItsRoleUpdateAdministrator_IsForbiddenAndNotSaved()
        {
            var stored = StoredRole("Role editor", PlatformConstants.Security.Permissions.SecurityRolesUpdate);
            _roleManagerMock.Setup(x => x.FindByIdAsync(stored.Id)).ReturnsAsync(stored);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            var result = await _controller.UpdateRole(StoredRole("Role editor", PlatformConstants.Security.Permissions.SecurityRolesUpdate, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator));

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Never());
        }

        [Fact]
        public async Task UpdateRole_RoleEditorChangesOtherPermissions_IsSaved()
        {
            var stored = StoredRole("Order desk", "order:read");
            _roleManagerMock.Setup(x => x.FindByIdAsync(stored.Id)).ReturnsAsync(stored);
            _roleManagerMock.Setup(x => x.UpdateAsync(It.IsAny<Role>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            var result = await _controller.UpdateRole(StoredRole("Order desk", "order:read", "order:update"));

            result.Result.Should().BeOfType<OkObjectResult>();
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Once());
        }

        // Review: only the roles the scopes allow are loaded with their permissions
        [Fact]
        public async Task GetUserManagementOptions_LoadsOnlyTheRolesInScope()
        {
            SetupRoleSearch(StoredRole("Operator"), StoredRole("Store admin"));
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery, ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.GetUserManagementOptions(accountType: "Customer");

            ((UserManagementOptions)((OkObjectResult)result.Result).Value).AssignableRoleNames.Should().Equal("Operator");
            _roleManagerMock.Verify(x => x.FindByNameAsync("Store admin"), Times.Never());
        }

        // Review: a caller without role permissions learns nothing about which roles exist
        [Theory]
        [InlineData("existing-role-id")]
        [InlineData(null)]
        public async Task UpdateRole_WithoutRolePermissions_IsForbiddenBeforeTheRoleIsLookedUp(string roleId)
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.UpdateRole(new Role { Id = roleId, Name = "Any role" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityRolesCreate);
            _roleManagerMock.Verify(x => x.FindByIdAsync(It.IsAny<string>()), Times.Never());
            _roleManagerMock.Verify(x => x.RoleExistsAsync(It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task TerminateUserSession_AsksOnlyForThatSession()
        {
            var stored = SetupStoredUser("Customer", false);
            UserSessionSearchCriteria criteria = null;
            _userSessionsSearchServiceMock
                .Setup(x => x.SearchAsync(It.IsAny<UserSessionSearchCriteria>(), It.IsAny<bool>()))
                .Callback((UserSessionSearchCriteria c, bool _) => criteria = c)
                .ReturnsAsync(new UserSessionSearchResult { Results = [new UserSession { Id = "session-1" }] });
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRevokeToken);

            var result = await _controller.TerminateUserSession(stored.Id, "session-1");

            result.Should().BeOfType<NoContentResult>();
            criteria.UserId.Should().Be(stored.Id);
            criteria.ObjectIds.Should().Equal("session-1");
        }

        [Fact]
        public async Task GetUserManagementOptions_UnknownUser_IsNotFound()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery);

            var result = await _controller.GetUserManagementOptions("missing");

            result.Result.Should().BeOfType<NotFoundResult>();
        }

        [Fact]
        public async Task UpdateUser_WithoutAccountType_KeepsTheStoredOne()
        {
            var stored = SetupStoredUser("Manager", false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var request = Request(stored, roleNames: []);
            request.UserType = null;

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.UserType == "Manager")), Times.Once());
        }

        [Theory]
        [InlineData(PlatformConstants.Security.SystemRoles.Administrator)]
        [InlineData(PlatformConstants.Security.SystemRoles.Manager)]
        [InlineData("__CUSTOMER")]
        public async Task UpdateRole_SystemRoleName_IsRejectedEvenForAnAdministrator(string roleName)
        {
            _controller.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("role", PlatformConstants.Security.SystemRoles.Administrator)], "authentication_type", "name", "role"));

            var result = await _controller.UpdateRole(new Role { Name = roleName });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _roleManagerMock.Verify(x => x.CreateAsync(It.IsAny<Role>()), Times.Never());
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Never());
        }

        [Fact]
        public async Task UpdateRole_WithRolesUpdate_IsSaved()
        {
            var role = _fixture.Create<Role>();
            _roleManagerMock.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(role);
            _roleManagerMock.Setup(x => x.UpdateAsync(It.IsAny<Role>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            var result = await _controller.UpdateRole(role);

            result.Result.Should().BeOfType<OkObjectResult>();
            _roleManagerMock.Verify(x => x.UpdateAsync(It.IsAny<Role>()), Times.Once());
        }

        [Fact]
        public async Task CreateRole_WithRolesUpdateOnly_IsForbidden()
        {
            var role = _fixture.Create<Role>();
            _roleManagerMock.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync((Role)null);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRolesUpdate);

            var result = await _controller.UpdateRole(role);

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityRolesCreate);
            _roleManagerMock.Verify(x => x.CreateAsync(It.IsAny<Role>()), Times.Never());
        }

        [Fact]
        public async Task ResetPassword_Administrator_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", true);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "support-id", UserName = "support" });

            var result = await _controller.ResetPassword(stored.UserName, new ResetPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task ChangePassword_Administrator_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", true);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "support-id", UserName = "support" });

            var result = await _controller.ChangePassword(stored.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userManagerMock.Verify(x => x.ChangePasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task UnlockUser_Administrator_WithoutPermission_IsForbidden()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            // Act
            var result = await _controller.UnlockUser(stored.Id);

            // Assert
            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userLockoutServiceMock.Verify(x => x.UnlockAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Theory]
        [InlineData("passwordReset")]
        [InlineData("emailConfirmation")]
        [InlineData("changeEmail")]
        [InlineData("userToken")]
        public async Task GenerateToken_ForAdministrator_WithoutPermission_IsForbidden(string kind)
        {
            var stored = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken);

            var result = kind switch
            {
                "passwordReset" => await _controller.GeneratePasswordResetToken(stored.Id),
                "emailConfirmation" => await _controller.GenerateEmailConfirmationToken(stored.Id),
                "changeEmail" => await _controller.GenerateChangeEmailToken(stored.Id, "new@example.com"),
                _ => await _controller.GenerateUserToken(stored.Id, "Default", "purpose"),
            };

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
            _userManagerMock.Verify(x => x.GenerateUserTokenAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task GeneratePasswordResetToken_RegularUser_IsAllowed()
        {
            var stored = SetupStoredUser("Manager", false);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(stored)).ReturnsAsync("token");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken, Scoped(Credentials, "Manager"));

            var result = await _controller.GeneratePasswordResetToken(stored.Id);

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be("token");
        }

        [Fact]
        public async Task TerminateSessions_OfAnAdministrator_WithoutPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", true);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRevokeToken);

            ShouldBeForbidden(await _controller.TerminateAllUserSessions(stored.Id), PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            ShouldBeForbidden(await _controller.TerminateUserSession(stored.Id, "session-id"), PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
            _userSessionsServiceMock.Verify(x => x.TerminateAllUserSessions(It.IsAny<string>()), Times.Never());
            _userSessionsServiceMock.Verify(x => x.TerminateUserSession(It.IsAny<string>()), Times.Never());
        }

        // A support user with a scoped update:role must not take over an account that holds more than it could grant
        // (review of PR 3197): a password reset, a token, a lock or a profile change is refused for such an account.
        [Fact]
        public async Task GeneratePasswordResetToken_ForUserWithRoleOutOfScope_IsForbidden()
        {
            var stored = SetupStoredUser("Customer", false, "Security manager");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityGenerateToken,
                Scoped(Credentials, "Customer"),
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.GeneratePasswordResetToken(stored.Id);

            ShouldBeForbidden(result.Result, "Security manager");
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task GeneratePasswordResetToken_ForUserWithRolesInScope_IsAllowed()
        {
            var stored = SetupStoredUser("Customer", false, "Operator");
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(stored)).ReturnsAsync("token");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityGenerateToken,
                Scoped(Credentials, "Customer"),
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var result = await _controller.GeneratePasswordResetToken(stored.Id);

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task ResetPassword_UserWithRoles_WithoutUpdateRole_IsForbidden()
        {
            var stored = SetupStoredUser("Manager", false, "Store admin");
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "support-id", UserName = "support" });
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdateCredentials);

            var result = await _controller.ResetPassword(stored.UserName, new ResetPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateRole);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task LockUser_UserOfAnotherAccountType_IsForbidden()
        {
            // Arrange
            var stored = SetupStoredUser("Manager", false, "Operator");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            // Act
            var result = await _controller.LockUser(stored.Id);

            // Assert
            ShouldBeForbidden(result.Result, "Manager");
            _userLockoutServiceMock.Verify(x => x.LockAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_EmailOfUserWithRoleOutOfScope_IsForbiddenAndNotSaved()
        {
            var stored = SetupStoredUser("Customer", false, "Security manager");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityUpdate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var request = Request(stored, roleNames: "Security manager");
            request.Email = "attacker@example.com";

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, "Security manager");
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task DeleteUsers_UserWithRoleOutOfScope_IsForbidden()
        {
            var stored = SetupStoredUser("Customer", false, "Security manager");
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityDelete,
                ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.Delete([stored.UserName]);

            ShouldBeForbidden(result, "Security manager");
            _userManagerMock.Verify(x => x.DeleteAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task ChangePassword_OwnAccount_IsNotCheckedForRoles()
        {
            // the own account is nobody else's to take over: a support user changes its own password
            var current = SetupStoredUser("Manager", false, "Customer care");
            _userManagerMock.Setup(x => x.HasPasswordAsync(current)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.ChangePasswordAsync(current, "old", "new")).ReturnsAsync(IdentityResult.Success);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(current);
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            await _controller.ChangePassword(current.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            _userManagerMock.Verify(x => x.ChangePasswordAsync(current, "old", "new"), Times.Once());
        }

        [Fact]
        public async Task TerminateUserSession_OfAnotherUser_IsNotFound()
        {
            // the route's user may be managed, but the session id belongs to someone else: nothing is revoked
            var stored = SetupStoredUser("Customer", false);
            _userSessionsSearchServiceMock
                .Setup(x => x.SearchAsync(It.Is<UserSessionSearchCriteria>(c => c.UserId == stored.Id), It.IsAny<bool>()))
                .ReturnsAsync(new UserSessionSearchResult { Results = [new UserSession { Id = "own-session" }], TotalCount = 1 });
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRevokeToken);

            var result = await _controller.TerminateUserSession(stored.Id, "administrators-session");

            result.Should().BeOfType<NotFoundResult>();
            _userSessionsServiceMock.Verify(x => x.TerminateUserSession(It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task TerminateUserSession_OwnedByTheUser_IsTerminated()
        {
            var stored = SetupStoredUser("Customer", false);
            _userSessionsSearchServiceMock
                .Setup(x => x.SearchAsync(It.Is<UserSessionSearchCriteria>(c => c.UserId == stored.Id), It.IsAny<bool>()))
                .ReturnsAsync(new UserSessionSearchResult { Results = [new UserSession { Id = "own-session" }], TotalCount = 1 });
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityRevokeToken);

            var result = await _controller.TerminateUserSession(stored.Id, "own-session");

            result.Should().BeOfType<NoContentResult>();
            _userSessionsServiceMock.Verify(x => x.TerminateUserSession("own-session"), Times.Once());
        }

        [Fact]
        public async Task SaveUserApiKey_AdministratorsKey_WithUpdateAdministrator_IsSaved()
        {
            // update:administrator opens an administrator account for every action, its API keys too; a key signs in as
            // its owner, so it also takes update:credentials, as a password for the administrator would
            SetupApiKeyUsers(SecurityManager());
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdateAdministrator, Credentials);

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = _administrator.Id });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task SaveUserApiKey_ForUserWithRoleOutOfScope_IsForbidden()
        {
            var stored = SetupStoredUser("Customer", false, "Security manager");
            SetCurrentPermissions(ScopedRoleAssignment((nameof(RoleScope), "Operator")));

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = stored.Id });

            result.Result.Should().BeOfType<ForbidResult>();
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never);
        }

        #endregion User access changes (roles, account type, administrators)

        #region Account sign-in methods (VCST-7360)

        private const string SignInMethods = PlatformConstants.Security.Permissions.SecurityUpdateSignInMethods;
        private const string SignInKeys = PlatformConstants.Security.Permissions.SecurityUpdateSignInKeys;
        private const string Credentials = PlatformConstants.Security.Permissions.SecurityUpdateCredentials;

        private static string Scoped(string permission, params string[] accountTypes)
        {
            var json = string.Join(",", accountTypes.Select(x => $"{{\"Type\":\"{nameof(AccountTypeScope)}\",\"Scope\":\"{x}\"}}"));
            return $"{permission}|[{json}]";
        }

        // The schemes stored for the user, kept by the mocked service, and the account type defaults; the methods of the
        // user are enabled as the real validator says from both
        private readonly List<UserAuthenticationScheme> _storedSchemes = [];
        private readonly SignInMethodDefaultsOptions _signInMethodDefaults = new();

        private void SetupSignInMethods(ApplicationUser user, bool passwordActive = true)
        {
            if (!passwordActive)
            {
                _storedSchemes.Add(new UserAuthenticationScheme { UserId = user.Id, Name = "Password", IsActive = false });
            }

            _userAuthenticationServiceMock
                .Setup(x => x.GetUserSchemesAsync(user.Id, It.IsAny<bool>()))
                .ReturnsAsync(() => _storedSchemes.Select(x => (UserAuthenticationScheme)x.Clone()).ToList());
            _userAuthenticationServiceMock
                .Setup(x => x.SaveUserSchemesAsync(user.Id, It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()))
                .Callback((string _, IList<UserAuthenticationScheme> schemes, IList<string> resetNames) =>
                {
                    _storedSchemes.RemoveAll(x => resetNames?.Contains(x.Name) == true);
                    foreach (var scheme in schemes)
                    {
                        _storedSchemes.RemoveAll(x => x.Name == scheme.Name);
                        _storedSchemes.Add(scheme);
                    }
                })
                .Returns(Task.CompletedTask);

            var validator = new UserSignInMethodValidator(_userAuthenticationServiceMock.Object, Options.Create(_signInMethodDefaults));
            _signInMethodValidator.Inner = validator;
            _userManagerMock.Setup(x => x.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);

            _signInMethodServiceMock
                .Setup(x => x.GetSignInMethodsAsync(user))
                .ReturnsAsync(() =>
                [
                    new SignInMethod { Kind = SignInMethodKind.Password, Name = "Password", IsActive = validator.IsAllowedAsync(user, "Password").GetAwaiter().GetResult(), CanDeleteKey = true },
                    new SignInMethod { Kind = SignInMethodKind.External, Name = "AzureAD", IsActive = validator.IsAllowedAsync(user, "AzureAD").GetAwaiter().GetResult(), CanDeleteKey = true, Keys = [new SignInKey { Id = "sso-1" }] },
                ]);

            // the platform's methods without a user: OTP has no keys, so its provider lists it only here
            _signInMethodServiceMock
                .Setup(x => x.GetSignInMethodsAsync(null))
                .ReturnsAsync(() =>
                [
                    new SignInMethod { Kind = SignInMethodKind.Password, Name = "Password" },
                    new SignInMethod { Kind = SignInMethodKind.External, Name = "AzureAD" },
                    new SignInMethod { Kind = "OTP", Name = "OTP" },
                ]);
        }

        // Setting another user's password (temporary, reset or change) needs update:credentials for the account type,
        // so update alone is no longer a way around it.
        private ApplicationUser SetupPasswordSetter(params string[] permissions)
        {
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "support-id", UserName = "support" });
            AddCurrentPermissions(permissions);
            return SetupStoredUser("Manager");
        }

        [Fact]
        public async Task SetTemporaryPassword_AlwaysRequiresAChangeAtTheNextSignIn()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityQuery, Credentials);
            user.PasswordExpired = false;
            SetupSignInMethods(user);
            _userManagerMock.Setup(x => x.FindByIdAsync(user.Id)).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _userManagerMock.Setup(x => x.ResetPasswordAsync(user, "token", "temp")).ReturnsAsync(IdentityResult.Success);

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "temp" });

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id && u.PasswordExpired)), Times.Once());
        }

        [Fact]
        public async Task ResetPassword_WithUpdateOnly_IsForbidden()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.ResetPassword(user.UserName, new ResetPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task ResetPassword_WithSetPasswordForAnotherAccountType_IsForbidden()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(Credentials, "Customer"));

            var result = await _controller.ResetPassword(user.UserName, new ResetPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, "Manager");
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task ResetPassword_WithSetPasswordForTheAccountType_SetsThePassword()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(Credentials, "Manager"));
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _userManagerMock.Setup(x => x.ResetPasswordAsync(user, "token", "new")).ReturnsAsync(IdentityResult.Success);

            await _controller.ResetPassword(user.UserName, new ResetPasswordRequest { NewPassword = "new" });

            _userManagerMock.Verify(x => x.ResetPasswordAsync(user, "token", "new"), Times.Once());
        }

        [Fact]
        public async Task ResetPassword_OfAnotherUser_IgnoresForcePasswordChangeFalse()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate, Credentials);
            user.PasswordExpired = false;
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _userManagerMock.Setup(x => x.ResetPasswordAsync(user, "token", "new")).ReturnsAsync(IdentityResult.Success);

            await _controller.ResetPassword(user.UserName, new ResetPasswordRequest { NewPassword = "new", ForcePasswordChangeOnNextSignIn = false });

            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id && u.PasswordExpired)), Times.Once());
        }

        [Fact]
        public async Task ChangePassword_OfAnotherUser_RequiresAChangeAtTheNextSignIn()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate, Credentials);
            user.PasswordExpired = false;
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(false);
            _userManagerMock.Setup(x => x.AddPasswordAsync(user, "new")).ReturnsAsync(IdentityResult.Success);

            await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { NewPassword = "new" });

            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id && u.PasswordExpired)), Times.Once());
        }

        // A set-password link goes to the user's email, and an SSO sign-in links by email: changing another user's email needs
        // update:credentials for the account type
        [Fact]
        public async Task UpdateUser_EmailChange_WithUpdateOnly_IsForbiddenAndNotSaved()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            var request = Request(stored);
            request.Email = "attacker@example.com";

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.SetEmailAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never());
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_EmailChange_WithCredentialsPermissionForAnotherAccountType_IsForbidden()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(Credentials, "Customer"));
            var request = Request(stored);
            request.Email = "attacker@example.com";

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, "Manager");
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_EmailChange_WithCredentialsPermissionForTheAccountType_IsSaved()
        {
            var stored = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.SetEmailAsync(It.IsAny<ApplicationUser>(), "new@example.com")).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(Credentials, "Manager"));
            var request = Request(stored);
            request.Email = "new@example.com";

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.SetEmailAsync(It.IsAny<ApplicationUser>(), "new@example.com"), Times.Once());
        }

        [Fact]
        public async Task UpdateUser_SameEmail_NeedsNoEmailPermission()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.Update(Request(stored));

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Once());
        }

        // VCST-7360 security review: a reset token lets its holder set the password (resetpasswordconfirm), so for another
        // user it needs update:credentials for the account type, like a temporary password
        [Theory]
        [InlineData("passwordReset")]
        [InlineData("userToken")]
        [InlineData("userTokenOtherCase")]
        public async Task GeneratePasswordResetToken_ForAnotherUser_WithoutCredentialsPermission_IsForbidden(string kind)
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken, Scoped(Credentials, "Customer"));

            var result = kind switch
            {
                "passwordReset" => await _controller.GeneratePasswordResetToken(stored.Id),
                "userToken" => await _controller.GenerateUserToken(stored.Id, "Default", UserManager<ApplicationUser>.ResetPasswordTokenPurpose),
                _ => await _controller.GenerateUserToken(stored.Id, "Default", "resetpassword"),
            };

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
            _userManagerMock.Verify(x => x.GenerateUserTokenAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task GenerateUserToken_OtherPurpose_NeedsNoCredentialsPermission()
        {
            var stored = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.GenerateUserTokenAsync(stored, "Default", "SomethingElse")).ReturnsAsync("token");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken);

            var result = await _controller.GenerateUserToken(stored.Id, "Default", "SomethingElse");

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        // VCST-7360 security review: PUT users must not add or remove another user's external logins without the
        // sign-in permissions (an added login would let its owner sign in as that user)
        [Fact]
        public async Task UpdateUser_RemovingAnotherUsersLogin_WithoutSignInKeys_IsForbidden()
        {
            var stored = SetupStoredUser("Manager");
            stored.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "victim-key" }];
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            var request = Request(stored);
            request.Logins = [];

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, SignInKeys);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_AddingALoginToAnotherUser_WithoutCredentialsPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(SignInKeys, "Manager"));
            var request = Request(stored);
            request.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "attacker-key" }];

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_SameLogins_NeedsNoSignInPermission()
        {
            var stored = SetupStoredUser("Manager");
            stored.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "key" }];
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            var request = Request(stored);
            request.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "key" }];

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Once());
        }

        [Fact]
        public async Task UpdateUser_LoginChanges_WithTheSignInPermissions_AreSaved()
        {
            var stored = SetupStoredUser("Manager");
            stored.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "old-key" }];
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(SignInKeys, "Manager"), Scoped(Credentials, "Manager"));
            var request = Request(stored);
            request.Logins = [new ApplicationUserLogin { LoginProvider = "AzureAD", ProviderKey = "new-key" }];

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Once());
        }

        [Fact]
        public async Task GenerateChangeEmailToken_WithoutCredentialsPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken);

            var result = await _controller.GenerateChangeEmailToken(stored.Id, "attacker@example.com");

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.GenerateChangeEmailTokenAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task ChangePassword_OfAnotherUser_WithUpdateOnly_IsForbidden()
        {
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.ChangePasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
            _userManagerMock.Verify(x => x.AddPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task GetUserSignInMethods_ListsKeylessMethods_WithTheirStateForTheAccount()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
            validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), "OTP")).ReturnsAsync(false);
            _signInMethodValidator.Inner = validator.Object;

            var result = await _controller.GetUserSignInMethods(user.Id);

            var otp = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>()
                .Which.Methods.Should().ContainSingle(x => x.Name == "OTP").Subject;
            otp.IsActive.Should().BeFalse();
            otp.Keys.Should().BeEmpty();
            otp.CanDeleteKey.Should().BeFalse();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_KeylessMethod_CanBeTurnedOff()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(SignInMethods);

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "OTP", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(user.Id,
                It.Is<IList<UserAuthenticationScheme>>(s => s.Single().Name == "OTP" && !s.Single().IsActive), It.IsAny<IList<string>>()), Times.Once());
        }

        private void SetPasswordSignInAllowed(bool allowed)
        {
            var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
            validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), "Password")).ReturnsAsync(allowed);
            validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.Is<string>(name => name != "Password"))).ReturnsAsync(true);
            _signInMethodValidator.Inner = validator.Object;
        }

        [Fact]
        public async Task CreateUser_WithPassword_WithoutCredentialsPermission_IsForbiddenAndNotCreated()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Customer", Password = "Secret#1234" });

            ShouldBeForbidden(result.Result, "PasswordNotAllowed");
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never());
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_WithPassword_WithCredentialsPermissionForTheAccountType_IsCreatedWithPassword()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>(), "Secret#1234")).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate, Scoped(Credentials, "Customer"));

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Customer", Password = "Secret#1234" });

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.CreateAsync(It.IsAny<ApplicationUser>(), "Secret#1234"), Times.Once());
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_WithPassword_WithCredentialsPermissionForAnotherAccountType_IsForbidden()
        {
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate, Scoped(Credentials, "Manager"));

            var result = await _controller.Create(new ApplicationUser { UserName = "new-user", UserType = "Customer", Password = "Secret#1234" });

            ShouldBeForbidden(result.Result, "account type Customer");
        }

        [Fact]
        public async Task CreateUser_EmployeeWithoutPassword_DisablesPasswordSignIn()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                .Callback((ApplicationUser user) => user.Id = "new-id")
                .ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityCreate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager")));

            var result = await _controller.Create(new ApplicationUser { UserName = "integration", UserType = "Manager" });

            result.Result.Should().BeOfType<OkObjectResult>();
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync("new-id",
                It.Is<IList<UserAuthenticationScheme>>(schemes => schemes.Count == 1 && schemes[0].Name == "Password" && !schemes[0].IsActive), It.IsAny<IList<string>>()), Times.Once());
        }

        [Fact]
        public async Task CreateUser_EmployeeWithoutPassword_PasswordOffByDefault_StoresNoSetting()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                .Callback((ApplicationUser user) => user.Id = "new-id")
                .ReturnsAsync(IdentityResult.Success);
            _signInMethodDefaults.AccountTypes["Manager"] = new Dictionary<string, bool> { ["Password"] = false };
            _signInMethodValidator.Inner = new UserSignInMethodValidator(_userAuthenticationServiceMock.Object, Options.Create(_signInMethodDefaults));
            SetCurrentPermissions(
                PlatformConstants.Security.Permissions.SecurityCreate,
                ScopedRoleAssignment((nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Manager")));

            var result = await _controller.Create(new ApplicationUser { UserName = "integration", UserType = "Manager" });

            result.Result.Should().BeOfType<OkObjectResult>();
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never());
        }

        [Fact]
        public async Task CreateUser_CustomerWithoutPassword_KeepsPasswordSignIn()
        {
            _userManagerMock.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityCreate);

            await _controller.Create(new ApplicationUser { UserName = "buyer", UserType = "Customer" });

            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never());
        }

        [Fact]
        public async Task GetUserSignInMethods_ReportsWhatTheCurrentUserMayChange()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery, Scoped(SignInKeys, "Manager"));

            var result = await _controller.GetUserSignInMethods(user.Id);

            var value = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>().Subject;
            value.CanUpdateMethods.Should().BeFalse();
            value.CanUpdateKeys.Should().BeTrue();
            value.Methods.Should().OnlyContain(x => !x.CanCreateKey && !x.CanRenameKey);
        }

        [Fact]
        public async Task UpdateUserSignInMethods_WithoutPermission_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery, Scoped(SignInKeys, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = false }]);

            ShouldBeForbidden(result.Result, SignInMethods);
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_DisablingPassword_RemovesThePasswordAndEndsSessions()
        {
            var user = SetupStoredUser("Manager");
            user.PasswordExpired = true;
            SetupSignInMethods(user);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.RemovePasswordAsync(user)).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(user.Id,
                It.Is<IList<UserAuthenticationScheme>>(schemes => schemes.Single().Name == "Password" && !schemes.Single().IsActive), It.IsAny<IList<string>>()), Times.Once());
            _userManagerMock.Verify(x => x.RemovePasswordAsync(user), Times.Once());
            _userManagerMock.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id && !u.PasswordExpired)), Times.Once());
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once());
            // Removing the password issues the new security stamp: no second one
            _userManagerMock.Verify(x => x.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_DisablingAnotherMethod_IssuesANewSecurityStampAndEndsSessions()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "AzureAD", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.RemovePasswordAsync(It.IsAny<ApplicationUser>()), Times.Never());
            _userManagerMock.Verify(x => x.UpdateSecurityStampAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)), Times.Once());
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once());
        }

        [Fact]
        public async Task GetUserSignInMethods_MethodWithoutSetting_FollowsTheAccountTypeDefault()
        {
            var user = SetupStoredUser("Manager");
            _signInMethodDefaults.AccountTypes["Manager"] = new Dictionary<string, bool> { ["Password"] = false };
            SetupSignInMethods(user);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery);

            var result = await _controller.GetUserSignInMethods(user.Id);

            var methods = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>().Subject.Methods;
            var password = methods.Should().ContainSingle(x => x.Name == "Password").Subject;
            password.IsActive.Should().BeFalse();
            password.IsCustom.Should().BeFalse();
            password.IsActiveByDefault.Should().BeFalse();
            var azure = methods.Should().ContainSingle(x => x.Name == "AzureAD").Subject;
            azure.IsActive.Should().BeTrue();
            azure.IsCustom.Should().BeFalse();
            azure.IsActiveByDefault.Should().BeTrue();
        }

        [Fact]
        public async Task GetUserSignInMethods_SettingOfTheAccount_IsCustom()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user, passwordActive: false);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityQuery);

            var result = await _controller.GetUserSignInMethods(user.Id);

            var password = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>()
                .Which.Methods.Should().ContainSingle(x => x.Name == "Password").Subject;
            password.IsActive.Should().BeFalse();
            password.IsCustom.Should().BeTrue();
            password.IsActiveByDefault.Should().BeTrue();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_BackToADefaultThatDisablesPassword_RemovesThePasswordAndEndsSessions()
        {
            var user = SetupStoredUser("Manager");
            _signInMethodDefaults.AccountTypes["Manager"] = new Dictionary<string, bool> { ["Password"] = false };
            _storedSchemes.Add(new UserAuthenticationScheme { UserId = user.Id, Name = "Password", IsActive = true });
            SetupSignInMethods(user);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.RemovePasswordAsync(user)).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = null }]);

            var password = result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>()
                .Which.Methods.Should().ContainSingle(x => x.Name == "Password").Subject;
            password.IsCustom.Should().BeFalse();
            password.IsActive.Should().BeFalse();
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(user.Id, It.Is<IList<UserAuthenticationScheme>>(schemes => schemes.Count == 0), It.Is<IList<string>>(names => names.Single() == "Password")), Times.Once());
            _userManagerMock.Verify(x => x.RemovePasswordAsync(user), Times.Once());
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_BackToADefaultThatEnablesTheMethod_EndsNoSessions()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user, passwordActive: false);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = null }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().BeEmpty();
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.IsAny<TerminateUserSessionsRequest>()), Times.Never());
            _userManagerMock.Verify(x => x.RemovePasswordAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_BackToDefaults_WithoutPermissionForTheAccountType_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user, passwordActive: false);
            SetCurrentPermissions(Scoped(SignInMethods, "Customer"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = null }]);

            ShouldBeForbidden(result.Result, "account type Manager");
            _userAuthenticationServiceMock.Verify(x => x.SaveUserSchemesAsync(It.IsAny<string>(), It.IsAny<IList<UserAuthenticationScheme>>(), It.IsAny<IList<string>>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_UnknownMethod_IsBadRequest()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(SignInMethods);

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Telepathy", IsActive = false }]);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
        }

        [Fact]
        public async Task RemoveUserSignInKey_UnlinksTheKeyAndPublishesTheEvent()
        {
            var user = SetupStoredUser("Manager");
            _signInMethodServiceMock.Setup(x => x.RemoveUserKeyAsync(user, "AzureAD", "sso-1")).ReturnsAsync(IdentityResult.Success);
            _userManagerMock.Setup(x => x.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(SignInKeys);

            var result = await _controller.RemoveUserSignInKey(user.Id, "AzureAD", "sso-1");

            result.Should().BeOfType<NoContentResult>();
            _eventPublisherMock.Verify(x => x.Publish(It.Is<UserSignInKeyRemovedEvent>(e => e.UserId == user.Id && e.SignInMethodName == "AzureAD"), It.IsAny<CancellationToken>()), Times.Once());
        }

        [Fact]
        public async Task SendSetPasswordLink_ForAnAccountTypeOutOfScope_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetCurrentPermissions(Scoped(SignInKeys, "Customer"));

            var result = await _controller.SendSetPasswordLink(user.Id);

            ShouldBeForbidden(result.Result, "account type Manager");
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task SendSetPasswordLink_WhenPasswordSignInIsDisabled_IsBadRequest()
        {
            var user = SetupStoredUser("Manager");
            SetCurrentPermissions(SignInKeys);
            SetPasswordSignInAllowed(false);

            var result = await _controller.SendSetPasswordLink(user.Id);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task SendSetPasswordLink_SendsTheLinkAndStartsTheTimeLimit()
        {
            var user = SetupStoredUser("Manager");
            SetCurrentPermissions(SignInKeys);
            _userManagerMock.Setup(x => x.IsInRoleAsync(user, It.IsAny<string>())).ReturnsAsync(false);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns([new AdminUIApp { Id = "platform", Url = "/apps/platform/" }]);

            var result = await _controller.SendSetPasswordLink(user.Id);

            result.Result.Should().BeOfType<OkObjectResult>();
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserRequestPasswordResetEvent>(), It.IsAny<CancellationToken>()), Times.Once);
            user.LastPasswordChangeRequestDate.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        }

        // VCST-7360 review: the link has the limits of a reset the user requests
        [Fact]
        public async Task SendSetPasswordLink_WithinTheTimeLimit_IsBadRequest()
        {
            var user = SetupStoredUser("Manager");
            user.LastPasswordChangeRequestDate = DateTime.UtcNow;
            SetCurrentPermissions(SignInKeys);
            _userManagerMock.Setup(x => x.IsInRoleAsync(user, It.IsAny<string>())).ReturnsAsync(false);

            var result = await _controller.SendSetPasswordLink(user.Id);

            result.Result.Should().BeOfType<BadRequestObjectResult>()
                .Which.Value.Should().BeOfType<SecurityResult>().Which.Errors.Should().ContainSingle(x => x.Contains("sent recently"));
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        // VCST-7360 review (alexeyshibanov): paths around the new permissions

        [Fact]
        public async Task SendSetPasswordLink_ToAManagerWithARoleTheCallerCannotGrant_IsForbidden()
        {
            // Managing another account needs every role of it to be grantable (VCST-7205), not only signInKeys
            var user = SetupStoredUser("Manager", false, "Security manager");
            SetCurrentPermissions(Scoped(SignInKeys, "Manager"));

            var result = await _controller.SendSetPasswordLink(user.Id);

            ShouldBeForbidden(result.Result, "update:role");
        }

        [Fact]
        public async Task RequestPasswordReset_CustomerAccount_SendsNoBackOfficeLink()
        {
            var user = new ApplicationUser { Id = "customer-reset", UserName = "buyer@test.com", Email = "buyer@test.com", UserType = "Customer" };
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);

            await _controller.RequestPasswordReset(user.UserName);

            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_RenamingAnotherUser_WithoutCredentialsPermission_IsForbidden()
        {
            // An SSO sign-in links an unlinked identity to the account with its user name
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            var request = Request(stored);
            request.UserName = "someone-elses-sso-name";

            var result = await _controller.Update(request);

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUser_UserNameCaseOnly_NeedsNoCredentialsPermission()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            var request = Request(stored);
            request.UserName = stored.UserName.ToUpperInvariant();

            var result = await _controller.Update(request);

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task GenerateUserToken_ChangeEmailPurpose_WithoutCredentialsPermission_IsForbidden()
        {
            var stored = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken);

            var result = await _controller.GenerateUserToken(stored.Id, "Default", "ChangeEmail:attacker@example.com");

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.GenerateUserTokenAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task GenerateUserToken_ChangeEmailPurpose_WithCredentialsPermission_IsAllowed()
        {
            var stored = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.GenerateUserTokenAsync(stored, "Default", "changeemail:new@example.com")).ReturnsAsync("token");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityGenerateToken, Scoped(Credentials, "Manager"));

            var result = await _controller.GenerateUserToken(stored.Id, "Default", "changeemail:new@example.com");

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task SaveUserApiKey_ForAnotherUser_WithoutCredentialsPermission_IsForbidden()
        {
            var owner = SetupStoredUser("Manager");
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = owner.Id });

            ShouldBeForbidden(result.Result, Credentials);
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never());
        }

        [Fact]
        public async Task RegenerateUserApiKey_ForAnotherUser_WithoutCredentialsPermission_IsForbidden()
        {
            var owner = SetupStoredUser("Manager");
            _userApiKeyServiceMock.Setup(x => x.GetApiKeyByIdAsync("key-2")).ReturnsAsync(new UserApiKey { Id = "key-2", UserId = owner.Id, IsActive = true });
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);

            var result = await _controller.RegenerateUserApiKey("key-2", Mock.Of<IApiKeyGenerator>());

            ShouldBeForbidden(result.Result, Credentials);
            _userApiKeyServiceMock.Verify(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>()), Times.Never());
        }

        [Fact]
        public async Task SaveUserApiKey_ForAnotherUser_WithCredentialsPermissionForTheAccountType_IsSaved()
        {
            var owner = SetupStoredUser("Manager");
            _userApiKeyServiceMock.Setup(x => x.SaveApiKeysAsync(It.IsAny<UserApiKey[]>())).ReturnsAsync((UserApiKey[] keys) => keys);
            SetCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate, Scoped(Credentials, "Manager"));

            var result = await _controller.SaveUserApiKey(new UserApiKey { UserId = owner.Id });

            result.Result.Should().BeOfType<OkObjectResult>();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_PasswordCannotBeRemoved_PutsTheSwitchesBack()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.RemovePasswordAsync(user)).ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "InvalidUserName", Description = "bad name" }));
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = false }]);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _storedSchemes.Should().BeEmpty("Password follows its default again, as before the request");
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.IsAny<TerminateUserSessionsRequest>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_PasswordAlreadyOffWithAPasswordLeft_RemovesItOnRetry()
        {
            // An earlier request turned Password off but could not remove the password: the same request repairs it
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user, passwordActive: false);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.RemovePasswordAsync(user)).ReturnsAsync(IdentityResult.Success);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "Password", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _userManagerMock.Verify(x => x.RemovePasswordAsync(user), Times.Once());
            _userSessionsServiceMock.Verify(x => x.TerminateUserSessions(It.Is<TerminateUserSessionsRequest>(r => r.UserId == user.Id)), Times.Once());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_StampCannotBeUpdated_IsBadRequestAndPutBack()
        {
            // Left off with the old stamp, a retry would find nothing newly disabled and keep the cookie sessions
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            _userManagerMock.Setup(x => x.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "Concurrency" }));
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "AzureAD", IsActive = false }]);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _storedSchemes.Should().BeEmpty();
        }

        // VCST-7360 review, round 2 (alexeyshibanov)

        [Fact]
        public async Task RequestPasswordReset_SeededAdministratorWithoutAccountType_SendsTheLink()
        {
            // The initial security migrations insert the admin account with no account type
            var user = new ApplicationUser { Id = "seeded-admin", UserName = "seeded-admin", Email = "admin@example.com", IsAdministrator = true, UserType = null };
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _userManagerMock.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns([new AdminUIApp { Id = "platform", Url = "/apps/platform/" }]);

            await _controller.RequestPasswordReset(user.UserName);

            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserRequestPasswordResetEvent>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task SendSetPasswordLink_ToAnAdministratorWithoutAccountType_SendsTheLink()
        {
            var user = SetupStoredUser(null, true);
            SetCurrentUser(new ApplicationUser { UserName = "admin", IsAdministrator = true });
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(user)).ReturnsAsync("token");
            _adminUIAppServiceMock.Setup(x => x.GetAdminUIs()).Returns([new AdminUIApp { Id = "platform", Url = "/apps/platform/" }]);

            var result = await _controller.SendSetPasswordLink(user.Id);

            result.Result.Should().BeOfType<OkObjectResult>();
        }


        [Fact]
        public async Task UpdateUserSignInMethods_EveryMethodOfTheOwnAccountOff_IsBadRequestAndPutBack()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentUser(user);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(user.Id);

            var result = await _controller.UpdateUserSignInMethods(user.Id,
            [
                new UserSignInMethodState { Name = "Password", IsActive = false },
                new UserSignInMethodState { Name = "AzureAD", IsActive = false },
                new UserSignInMethodState { Name = "OTP", IsActive = false },
            ]);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _storedSchemes.Should().BeEmpty();
            _userManagerMock.Verify(x => x.RemovePasswordAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task UpdateUserSignInMethods_EveryMethodOfAnotherAccountOff_IsSaved()
        {
            // An integration account may work with API keys only
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"));

            var result = await _controller.UpdateUserSignInMethods(user.Id,
            [
                new UserSignInMethodState { Name = "Password", IsActive = false },
                new UserSignInMethodState { Name = "AzureAD", IsActive = false },
                new UserSignInMethodState { Name = "OTP", IsActive = false },
            ]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().HaveCount(3);
        }

        [Fact]
        public async Task RemoveUserSignInKey_OwnAccount_KeepsTheLastKeyGuard()
        {
            var user = SetupStoredUser("Manager");
            SetCurrentUser(user);
            AddCurrentPermissions(Scoped(SignInKeys, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(user.Id);
            _signInMethodServiceMock.Setup(x => x.DeleteKeyAsync(user, "AzureAD", "sso-1"))
                .ReturnsAsync(IdentityResult.Failed(SignInMethodErrorDescriber.LastSignInKey()));

            var result = await _controller.RemoveUserSignInKey(user.Id, "AzureAD", "sso-1");

            result.Should().BeOfType<BadRequestObjectResult>();
            _signInMethodServiceMock.Verify(x => x.RemoveUserKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        // VCST-7360 review (third round)

        [Fact]
        public async Task ChangePassword_PasswordOffForTheAccount_IsNotAFailedAttempt()
        {
            // A refusal for a disabled method says nothing about a guessed password: counting it would let repeated calls lock the account out
            var user = SetupPasswordSetter(PlatformConstants.Security.Permissions.SecurityQuery, Credentials);
            _userManagerMock.Setup(x => x.HasPasswordAsync(user)).ReturnsAsync(false);
            _userManagerMock.Setup(x => x.AddPasswordAsync(user, "new")).ReturnsAsync(IdentityResult.Failed(SignInMethodErrorDescriber.PasswordSignInDisabled()));

            var result = await _controller.ChangePassword(user.UserName, new ChangePasswordRequest { NewPassword = "new" });

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SecurityResult>().Which.Succeeded.Should().BeFalse();
            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task RemoveUserSignInKey_StampCannotBeUpdated_IsBadRequest()
        {
            var user = SetupStoredUser("Manager");
            _signInMethodServiceMock.Setup(x => x.RemoveUserKeyAsync(user, "AzureAD", "sso-1")).ReturnsAsync(IdentityResult.Success);
            _userManagerMock.Setup(x => x.UpdateSecurityStampAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Code = "Concurrency" }));
            SetCurrentPermissions(SignInKeys);

            var result = await _controller.RemoveUserSignInKey(user.Id, "AzureAD", "sso-1");

            result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<SecurityResult>()
                .Which.Errors.Should().ContainSingle().Which.Should().Contain("sessions");
        }

        [Fact]
        public async Task SetTemporaryPassword_AdministratorWhenPasswordChangeByAdminIsOff_IsForbidden()
        {
            var passwordOptions = new Mock<IOptions<PasswordOptionsExtended>>();
            passwordOptions.Setup(x => x.Value).Returns(new PasswordOptionsExtended { PasswordChangeByAdminEnabled = false });
            _controller = CreateSecurityController(passwordOptions: passwordOptions, securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "admin", IsAdministrator = true });
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "temp" });

            result.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task GetUserSignInMethods_AdministratorWhenPasswordChangeByAdminIsOff_OffersNoTemporaryPassword()
        {
            var passwordOptions = new Mock<IOptions<PasswordOptionsExtended>>();
            passwordOptions.Setup(x => x.Value).Returns(new PasswordOptionsExtended { PasswordChangeByAdminEnabled = false });
            _controller = CreateSecurityController(passwordOptions: passwordOptions, securityOptions: CreateSecurityOptions());
            SetCurrentUser(new ApplicationUser { Id = "admin-id", UserName = "admin", IsAdministrator = true });
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);

            var result = await _controller.GetUserSignInMethods(user.Id);

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>().Which.CanSetPassword.Should().BeFalse();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_StoresTheMethodNameAsTheMethodHasIt()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(SignInMethods);

            var result = await _controller.UpdateUserSignInMethods(user.Id, [new UserSignInMethodState { Name = "azuread", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().ContainSingle().Which.Name.Should().Be("AzureAD");
        }

        [Fact]
        public async Task ChangePassword_OwnSuccessfulChange_IsNotAFailedAttempt()
        {
            var current = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.HasPasswordAsync(current)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.ChangePasswordAsync(current, "old", "new")).ReturnsAsync(IdentityResult.Success);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(current);
            AddCurrentPermissions(PlatformConstants.Security.Permissions.SecurityUpdate);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            await _controller.ChangePassword(current.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            _userManagerMock.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never());
            _userManagerMock.Verify(x => x.ResetAccessFailedCountAsync(current), Times.Once());
        }

        // The password endpoints for any user need security:query as base and the permission of the action; the user's own
        // password through them still needs security:update. API keys keep security:update: a key is not checked against the
        // account's sign-in methods.

        [Theory]
        [InlineData(nameof(SecurityController.ChangePassword))]
        [InlineData(nameof(SecurityController.ResetPassword))]
        [InlineData(nameof(SecurityController.SetTemporaryPassword))]
        [InlineData(nameof(SecurityController.SendSetPasswordLink))]
        public void PasswordEndpoint_NeedsSecurityQueryAsBase(string methodName)
        {
            BasePermissionOf(methodName).Should().Be(PlatformConstants.Security.Permissions.SecurityQuery);
        }

        [Theory]
        [InlineData(nameof(SecurityController.SaveUserApiKey))]
        [InlineData(nameof(SecurityController.RegenerateUserApiKey))]
        [InlineData(nameof(SecurityController.UpdateUserApiKey))]
        public void ApiKeyEndpoint_KeepsSecurityUpdateAsBase(string methodName)
        {
            BasePermissionOf(methodName).Should().Be(PlatformConstants.Security.Permissions.SecurityUpdate);
        }

        private static string BasePermissionOf(string methodName)
        {
            return typeof(SecurityController).GetMethods().Single(x => x.Name == methodName)
                .GetCustomAttributes(typeof(AuthorizeAttribute), false).Cast<AuthorizeAttribute>().Single().Policy;
        }

        [Fact]
        public async Task ChangePassword_OwnAccountThroughUsersEndpoint_WithoutSecurityUpdate_IsForbidden()
        {
            var current = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.HasPasswordAsync(current)).ReturnsAsync(true);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(current);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.ChangePassword(current.UserName, new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdate);
            _userManagerMock.Verify(x => x.ChangePasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task ChangeCurrentUserPassword_WithoutSecurityUpdate_ChangesIt()
        {
            var current = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.HasPasswordAsync(current)).ReturnsAsync(true);
            _userManagerMock.Setup(x => x.ChangePasswordAsync(current, "old", "new")).ReturnsAsync(IdentityResult.Success);
            _controller = CreateSecurityController(securityOptions: CreateSecurityOptions());
            SetCurrentUser(current);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            await _controller.ChangeCurrentUserPassword(new ChangePasswordRequest { OldPassword = "old", NewPassword = "new" });

            _userManagerMock.Verify(x => x.ChangePasswordAsync(current, "old", "new"), Times.Once());
        }

        [Fact]
        public async Task ResetPassword_OwnAccount_WithoutSecurityUpdate_IsForbidden()
        {
            var current = SetupStoredUser("Manager");
            SetCurrentUser(current);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.ResetPassword(current.UserName, new ResetPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdate);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        // VCST-7360 code review: the own account through the endpoints that manage other accounts

        [Fact]
        public async Task SetTemporaryPassword_OwnAccount_IsForbidden()
        {
            // Whoever holds a session of the account must not set its password without the current one
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(Credentials, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.SetTemporaryPassword(current.Id, new TemporaryPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, "changepassword");
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        // VCST-7360 QA: the own password is changed with the current one, so no set-password link either
        [Fact]
        public async Task SendSetPasswordLink_OwnAccount_IsForbidden()
        {
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInKeys, "Manager"), Scoped(Credentials, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);
            _userManagerMock.Setup(x => x.GeneratePasswordResetTokenAsync(current)).ReturnsAsync("token");

            var result = await _controller.SendSetPasswordLink(current.Id);

            ShouldBeForbidden(result.Result, "changepassword");
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task GetUserSignInMethods_OwnAccount_OffersNoTemporaryPassword()
        {
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(Credentials, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.GetUserSignInMethods(current.Id);

            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<UserSignInMethodsResult>().Which.CanSetPassword.Should().BeFalse();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_TurningOnAMethodOfTheOwnAccount_IsForbidden()
        {
            // A method an administrator turned off stays off: the account's user cannot turn it back on
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current, passwordActive: false);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id, [new UserSignInMethodState { Name = "Password", IsActive = true }]);

            ShouldBeForbidden(result.Result, "Password");
            _storedSchemes.Should().ContainSingle(x => x.Name == "Password" && !x.IsActive);
        }

        [Fact]
        public async Task UpdateUserSignInMethods_ResettingAnOffMethodOfTheOwnAccountToAnEnabledDefault_IsForbidden()
        {
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current, passwordActive: false);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id, [new UserSignInMethodState { Name = "Password", IsActive = null }]);

            ShouldBeForbidden(result.Result, "Password");
            _storedSchemes.Should().ContainSingle(x => x.Name == "Password" && !x.IsActive);
        }

        [Fact]
        public async Task UpdateUserSignInMethods_PinningAMethodOfTheOwnAccountThatIsOnByDefault_IsForbidden()
        {
            // An own row would keep the method on after the account type defaults turn it off
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id, [new UserSignInMethodState { Name = "Password", IsActive = true }]);

            ShouldBeForbidden(result.Result, "Password");
            _storedSchemes.Should().BeEmpty();
        }

        [Fact]
        public async Task UpdateUserSignInMethods_KeepingAnOwnMethodOnThatIsStoredOn_IsSaved()
        {
            // The blade sends every switch: a method already on by the account's own row is sent on again
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            _storedSchemes.Add(new UserAuthenticationScheme { UserId = current.Id, Name = "Password", IsActive = true });
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id,
                [new UserSignInMethodState { Name = "Password", IsActive = true }, new UserSignInMethodState { Name = "AzureAD", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().Contain(x => x.Name == "Password" && x.IsActive).And.Contain(x => x.Name == "AzureAD" && !x.IsActive);
        }

        [Fact]
        public async Task UpdateUserSignInMethods_TurningOffAMethodOfTheOwnAccount_IsSaved()
        {
            var current = SetupStoredUser("Manager");
            SetupSignInMethods(current);
            SetCurrentUser(current);
            AddCurrentPermissions(Scoped(SignInMethods, "Manager"));
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id, [new UserSignInMethodState { Name = "AzureAD", IsActive = false }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().ContainSingle(x => x.Name == "AzureAD" && !x.IsActive);
        }

        [Fact]
        public async Task UpdateUserSignInMethods_AdministratorTurnsOnAMethodOfItsOwnAccount_IsSaved()
        {
            var current = SetupStoredUser("Administrator", true);
            SetupSignInMethods(current, passwordActive: false);
            SetCurrentUser(current);
            _userManagerMock.Setup(x => x.GetUserId(It.IsAny<ClaimsPrincipal>())).Returns(current.Id);

            var result = await _controller.UpdateUserSignInMethods(current.Id, [new UserSignInMethodState { Name = "Password", IsActive = true }]);

            result.Result.Should().BeOfType<OkObjectResult>();
            _storedSchemes.Should().ContainSingle(x => x.Name == "Password" && x.IsActive);
        }

        // VCST-7360 review (first round): the new endpoints refused

        [Fact]
        public async Task SetTemporaryPassword_WithSignInKeysOnly_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(Scoped(SignInKeys, "Manager"));

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, Credentials);
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task SetTemporaryPassword_ForAnAccountTypeOutOfScope_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(Scoped(Credentials, "Customer"));

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, "Manager");
        }

        [Fact]
        public async Task SetTemporaryPassword_ToAnAdministrator_WithoutUpdateAdministrator_IsForbidden()
        {
            var user = SetupStoredUser("Administrator", true);
            SetupSignInMethods(user);
            SetCurrentPermissions(Credentials);

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "new" });

            ShouldBeForbidden(result.Result, PlatformConstants.Security.Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public async Task SetTemporaryPassword_PasswordOffForTheAccount_IsBadRequest()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user, passwordActive: false);
            SetCurrentPermissions(Scoped(Credentials, "Manager"));

            var result = await _controller.SetTemporaryPassword(user.Id, new TemporaryPasswordRequest { NewPassword = "new" });

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userManagerMock.Verify(x => x.ResetPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task RemoveUserSignInKey_WithoutSignInKeys_IsForbidden()
        {
            var user = SetupStoredUser("Manager");
            SetupSignInMethods(user);
            SetCurrentPermissions(Scoped(SignInMethods, "Manager"), Scoped(Credentials, "Manager"));

            var result = await _controller.RemoveUserSignInKey(user.Id, "AzureAD", "sso-1");

            ShouldBeForbidden(result, SignInKeys);
            _signInMethodServiceMock.Verify(x => x.RemoveUserKeyAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never());
        }

        [Fact]
        public async Task SendSetPasswordLink_ToACustomer_IsBadRequest()
        {
            // By account type: the __customer system role is never stored, so a role check would pass every account
            var user = SetupStoredUser("Customer");
            SetCurrentPermissions(SignInKeys);

            var result = await _controller.SendSetPasswordLink(user.Id);

            result.Result.Should().BeOfType<BadRequestObjectResult>();
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task RequestPasswordReset_WhenPasswordSignInIsDisabled_SendsNothing()
        {
            var user = SetupStoredUser("Manager");
            _userManagerMock.Setup(x => x.IsInRoleAsync(user, It.IsAny<string>())).ReturnsAsync(false);
            SetPasswordSignInAllowed(false);

            var result = await _controller.RequestPasswordReset(user.UserName);

            result.Should().BeOfType<OkResult>();
            _userManagerMock.Verify(x => x.GeneratePasswordResetTokenAsync(It.IsAny<ApplicationUser>()), Times.Never());
        }

        [Fact]
        public async Task Login_WhenPasswordSignInIsDisabled_IsRefusedWithoutCheckingThePassword()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser { Id = "user-1", UserName = "manager@test.com" };
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);
            SetPasswordSignInAllowed(false);

            // Act
            var result = await _controller.Login(new LoginRequest { UserName = user.UserName, Password = Password });

            // Assert
            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(SignInResult.Failed);
            _signInManagerMock.Verify(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
            _signInManagerMock.Verify(x => x.SignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<BeforeUserLoginEvent>(), It.IsAny<CancellationToken>()), Times.Never);
            _eventPublisherMock.Verify(x => x.Publish(It.IsAny<UserLoginEvent>(), It.IsAny<CancellationToken>()), Times.Never);

            var attempt = attempts.Should().ContainSingle().Subject;
            attempt.Succeeded.Should().BeFalse();
            attempt.UserId.Should().Be(user.Id);
            attempt.FailureReason.Should().Be(SignInFailureReason.SignInMethodDisabled);
            attempt.SignInType.Should().Be(SignInType.Password);
        }

        [Fact]
        public async Task Login_WhenPasswordSignInIsDisabledByTheAccountTypeDefault_RecordsTheDefaultAsTheReason()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser { Id = "user-1", UserName = "customer@test.com", UserType = "Customer" };
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);

            var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
            validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>())).ReturnsAsync(false);
            validator.Setup(x => x.GetDenialReasonAsync(It.IsAny<ApplicationUser>(), "Password")).ReturnsAsync(SignInFailureReason.SignInMethodDisabledByDefault);
            _signInMethodValidator.Inner = validator.Object;

            // Act
            var result = await _controller.Login(new LoginRequest { UserName = user.UserName, Password = Password });

            // Assert
            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(SignInResult.Failed);
            _signInManagerMock.Verify(x => x.PasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<bool>()), Times.Never);
            attempts.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.SignInMethodDisabledByDefault);
        }

        [Fact]
        public async Task Login_WhenPasswordSignInIsEnabled_SignsIn()
        {
            // Arrange
            var attempts = CaptureSignInAttempts();
            var user = new ApplicationUser { Id = "user-1", UserName = "manager@test.com" };
            _userManagerMock.Setup(x => x.FindByNameAsync(user.UserName)).ReturnsAsync(user);
            _userManagerMock.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
            SetPasswordSignInAllowed(true);

            // Act
            var result = await _controller.Login(new LoginRequest { UserName = user.UserName, Password = Password });

            // Assert
            result.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<SignInResult>().Which.Succeeded.Should().BeTrue();
            _signInManagerMock.Verify(x => x.PasswordSignInAsync(user, Password, It.IsAny<bool>(), true), Times.Once);
            _signInManagerMock.Verify(x => x.SignInAsync(user, It.IsAny<bool>(), SignInType.Password), Times.Once);
            attempts.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
        }

        #endregion Account sign-in methods (VCST-7360)
    

        /// <summary>
        /// The validator the controller gets, switched per test: allows every method until a test sets one.
        /// </summary>
        private sealed class SwitchableSignInMethodValidator : IUserSignInMethodValidator
        {
            public IUserSignInMethodValidator Inner { get; set; }

            public Task<bool> IsAllowedAsync(ApplicationUser user, string signInMethodName)
            {
                return Inner?.IsAllowedAsync(user, signInMethodName) ?? Task.FromResult(true);
            }

            public bool IsActiveByDefault(ApplicationUser user, string signInMethodName)
            {
                return Inner?.IsActiveByDefault(user, signInMethodName) ?? true;
            }

            public Task<string> GetDenialReasonAsync(ApplicationUser user, string signInMethodName)
            {
                return Inner?.GetDenialReasonAsync(user, signInMethodName) ?? Task.FromResult<string>(null);
            }
        }
    }
}
