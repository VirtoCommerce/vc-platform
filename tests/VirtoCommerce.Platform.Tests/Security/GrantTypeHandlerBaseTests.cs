using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Exceptions;
using VirtoCommerce.Platform.Security.OpenIddict;
using Xunit;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.SystemRoles;
using SignInResult = Microsoft.AspNetCore.Mvc.SignInResult;

namespace VirtoCommerce.Platform.Tests.Security;

public class GrantTypeHandlerBaseTests
{
    private const string _grantType = "test_grant";
    private const string _signInType = "TestSignIn";
    private const string _backOfficeScheme = "Identity.Application";
    private const string _tokenScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;
    private const string _noRole = null;

    [Fact]
    public async Task HandleAsync_Should_ReturnBadRequest_When_AuthenticationFails()
    {
        var authError = new TokenResponse { Code = "bad_credential" };
        var context = CreateContext(validationResult: GrantValidationResult.Fail(authError), failureReason: SignInFailureReason.InvalidPassword);

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequest.Value.Should().BeSameAs(authError);
        context.SignInManager.Verify(x => x.CanSignInAsync(It.IsAny<ApplicationUser>()), Times.Never);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.InvalidPassword);
    }

    [Fact]
    public async Task HandleAsync_Should_ReturnTheGrantErrorResult_When_GrantFailsWithAnActionResult()
    {
        var errorResult = new ForbidResult();
        var context = CreateContext(validationResult: GrantValidationResult.Fail(errorResult), failureReason: SignInFailureReason.Forbidden);

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        actionResult.Should().BeSameAs(errorResult);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.Forbidden);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleAsync_Should_ReturnBadRequest_When_UserCannotSignIn(bool isLockedOut)
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));

        context.SignInManager
            .Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(false);

        context.UserManager
            .Setup(x => x.IsLockedOutAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(isLockedOut);

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        ((TokenResponse)badRequest.Value).Code.Should().Be("sign_in_not_allowed");
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.NotAllowed);
    }

    // VCST-7360: a grant of a module (passkey, OTP) signs in with the method named like its SignInType, which can be
    // disabled for the user
    [Theory]
    [InlineData(false, "login_failed")]
    [InlineData(true, "sign_in_method_disabled")]
    public async Task HandleAsync_Should_ReturnBadRequest_When_SignInMethodIsDisabledForUser(bool detailedErrors, string expectedErrorCode)
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1", Email = "buyer@acme.com" };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));
        context.RequestContext.DetailedErrors = detailedErrors;

        context.SignInManager
            .Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(true);

        var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
        validator.Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), _signInType)).ReturnsAsync(false);
        var services = new ServiceCollection().AddSingleton(validator.Object).BuildServiceProvider();
        context.SignInManager.Object.Context = new DefaultHttpContext { RequestServices = services };

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        ((TokenResponse)badRequest.Value).Code.Should().Be(expectedErrorCode);
        validator.Verify(x => x.IsAllowedAsync(It.Is<ApplicationUser>(u => u.Id == user.Id), _signInType), Times.Once);
        context.UserManager.Verify(x => x.IsLockedOutAsync(It.IsAny<ApplicationUser>()), Times.Never);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.SignInMethodDisabled);
    }

    [Theory]
    [InlineData(true, "user_is_temporary_locked_out")]
    [InlineData(false, "login_failed")]
    public async Task HandleAsync_Should_ReturnBadRequest_When_UserIsLockedOut(bool detailedErrors, string expectedErrorCode)
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));
        context.RequestContext.DetailedErrors = detailedErrors;

        context.SignInManager
            .Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(true);

        context.UserManager
            .Setup(x => x.IsLockedOutAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(true);

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        ((TokenResponse)badRequest.Value).Code.Should().Be(expectedErrorCode);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.LockedOut);
    }

    [Theory]
    [InlineData(_tokenScheme, Customer, typeof(SignInResult), null)]
    [InlineData(_backOfficeScheme, Customer, typeof(BadRequestObjectResult), SignInFailureReason.NotAllowed)]
    [InlineData(_backOfficeScheme, Manager, typeof(SignInResult), null)]
    [InlineData(_backOfficeScheme, _noRole, typeof(SignInResult), null)]
    public async Task HandleAsync_Should_DenyCustomer_When_SigningInToBackOffice(string authenticationScheme, string role, Type expectedResultType, string expectedFailureReason)
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));
        context.RequestContext.AuthenticationScheme = authenticationScheme;
        context.SignInManager.Object.UserManager = context.UserManager.Object;

        context.SignInManager
            .Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(true);

        context.SignInManager
            .Setup(x => x.CreateUserPrincipalAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)))
            .ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        context.UserManager
            .Setup(x => x.IsInRoleAsync(It.Is<ApplicationUser>(u => u.Id == user.Id), It.IsAny<string>()))
            .ReturnsAsync((ApplicationUser _, string checkedRole) => checkedRole == role);

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        actionResult.Should().BeOfType(expectedResultType);
        VerifySignInAttempt(context, succeeded: expectedFailureReason is null, expectedFailureReason);
    }

    [Fact]
    public async Task HandleAsync_Should_ReturnBadRequest_When_ARequestValidatorRejects()
    {
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var validatorError = new TokenResponse { Code = "custom_error" };
        var validator = new Mock<ITokenRequestValidator>();
        validator.Setup(x => x.ValidateAsync(It.IsAny<TokenRequestContext>()))
            .Callback<TokenRequestContext>(x => x.FailureReason = SignInFailureReason.LockedOut)
            .ReturnsAsync((IList<TokenResponse>)[validatorError]);

        var context = CreateContext(
            validationResult: GrantValidationResult.Succeed(user),
            requestValidators: [validator.Object]);
        context.SignInManager.Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(true);

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequest.Value.Should().BeSameAs(validatorError);
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<BeforeUserLoginEvent>()), Times.Never);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.LockedOut);
    }

    [Fact]
    public async Task HandleAsync_Should_ReturnTheErrorOfTheHighestPriorityValidator()
    {
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var lowPriorityError = new TokenResponse { Code = "low_priority_error" };
        var highPriorityError = new TokenResponse { Code = "high_priority_error" };

        var context = CreateContext(
            validationResult: GrantValidationResult.Succeed(user),
            requestValidators: [CreateRejectingValidator(1, lowPriorityError), CreateRejectingValidator(10, highPriorityError)]);

        context.SignInManager.Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(true);

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequest.Value.Should().BeSameAs(highPriorityError);
    }

    [Fact]
    public async Task HandleAsync_Should_ReturnBadRequest_When_UpdatingLastLoginDateThrows()
    {
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));
        context.SignInManager.Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(true);
        context.SignInManager.Object.UserManager = context.UserManager.Object;
        context.SignInManager.Setup(x => x.CreateUserPrincipalAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity()));
        context.UserManager.Setup(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ThrowsAsync(new DuplicateEmailException("duplicate"));

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        ((TokenResponse)badRequest.Value).Code.Should().Be("duplicate_email_login_attempt");
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.DuplicateEmail);
    }

    [Fact]
    public async Task HandleAsync_Should_SignIn_And_RunTheFullPipeline_When_AuthenticationSucceeds()
    {
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var claimProvider = new Mock<ITokenClaimProvider>();
        var requestHandler = new Mock<ITokenRequestHandler>();

        var context = CreateContext(
            validationResult: GrantValidationResult.Succeed(user),
            claimProviders: [claimProvider.Object],
            requestHandlers: [requestHandler.Object]);
        context.SignInManager.Setup(x => x.CanSignInAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(true);
        context.SignInManager.Object.UserManager = context.UserManager.Object;
        context.SignInManager.Setup(x => x.CreateUserPrincipalAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        var signInResult = actionResult.Should().BeOfType<SignInResult>().Subject;
        signInResult.Principal.Should().NotBeNull();
        signInResult.Principal.FindFirstValue(ClaimTypes.AuthenticationMethod).Should().Be(_signInType);
        context.RequestContext.User.LastLoginDate.Should().NotBeNull();
        context.UserManager.Verify(x => x.UpdateAsync(It.Is<ApplicationUser>(u => u.Id == user.Id)), Times.Once);
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<BeforeUserLoginEvent>()), Times.Once);
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<UserLoginEvent>()), Times.Once);
        requestHandler.Verify(x => x.HandleAsync(It.Is<ApplicationUser>(u => u.Id == user.Id), context.RequestContext), Times.Once);
        claimProvider.Verify(x => x.SetClaimsAsync(It.IsAny<ClaimsPrincipal>(), context.RequestContext), Times.Once);
        VerifySignInAttempt(context, succeeded: true, failureReason: null);
    }

    [Fact]
    public async Task HandleAsync_Should_HonorOverridesThatSkipSignInCheckAndLastLoginUpdate()
    {
        // Proves CanSignInAsync/LastLoginDate/Before-AfterSignIn are each independently skippable.
        var user = new ApplicationUser { Email = "buyer@acme.com" };
        var context = CreateContext(GrantValidationResult.Succeed(user), skipOptionalSteps: true);
        context.SignInManager.Object.UserManager = context.UserManager.Object;
        context.SignInManager.Setup(x => x.CreateUserPrincipalAsync(It.Is<ApplicationUser>(u => u.Id == user.Id))).ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity()));

        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        actionResult.Should().BeOfType<SignInResult>();
        context.SignInManager.Verify(x => x.CanSignInAsync(It.IsAny<ApplicationUser>()), Times.Never);
        context.UserManager.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
        context.RequestContext.User.LastLoginDate.Should().BeNull();
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<BeforeUserLoginEvent>()), Times.Never);
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<UserLoginEvent>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_Should_ReturnTheTwoFactorChallenge_When_TwoFactorIsRequired()
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com", EmailConfirmed = true, TwoFactorEnabled = true };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user));

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        actionResult.Should().BeSameAs(context.ChallengeResult);
        context.SignInManager.Verify(x => x.CreateUserPrincipalAsync(It.IsAny<ApplicationUser>()), Times.Never);
        context.EventPublisher.Verify(x => x.Publish(It.IsAny<BeforeUserLoginEvent>()), Times.Never);
        VerifySignInAttempt(context, succeeded: false, SignInFailureReason.RequiresTwoFactor);
    }

    [Fact]
    public async Task HandleAsync_Should_ChallengeBeforeTheRequestValidators_When_TwoFactorIsRequired()
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com", EmailConfirmed = true, TwoFactorEnabled = true };
        var validator = new Mock<ITokenRequestValidator>();
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user), requestValidators: [validator.Object]);

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        actionResult.Should().BeSameAs(context.ChallengeResult);
        validator.Verify(x => x.ValidateAsync(It.IsAny<TokenRequestContext>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_Should_SignIn_When_TheGrantDoesNotRequireTwoFactor()
    {
        // Arrange
        var user = new ApplicationUser { Email = "buyer@acme.com", EmailConfirmed = true, TwoFactorEnabled = true };
        var context = CreateContext(validationResult: GrantValidationResult.Succeed(user), twoFactorRequired: false);

        // Act
        var actionResult = await context.Handler.HandleAsync(context.RequestContext);

        // Assert
        actionResult.Should().BeOfType<SignInResult>();
        context.TwoFactorSignInService.Verify(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        VerifySignInAttempt(context, succeeded: true, failureReason: null);
    }

    private static void VerifySignInAttempt(TestContext context, bool succeeded, string failureReason)
    {
        context.EventPublisher.Verify(x => x.Publish(It.Is<UserSignInAttemptEvent>(e =>
            e.Succeeded == succeeded &&
            e.FailureReason == failureReason &&
            e.SignInType == _signInType)), Times.Once);
    }

    private static ITokenRequestValidator CreateRejectingValidator(int priority, TokenResponse error)
    {
        var validator = new Mock<ITokenRequestValidator>();
        validator.SetupGet(x => x.Priority).Returns(priority);
        validator.Setup(x => x.ValidateAsync(It.IsAny<TokenRequestContext>())).ReturnsAsync((IList<TokenResponse>)[error]);

        return validator.Object;
    }

    private static TestContext CreateContext(
        GrantValidationResult validationResult,
        IEnumerable<ITokenRequestValidator> requestValidators = null,
        IEnumerable<ITokenClaimProvider> claimProviders = null,
        IEnumerable<ITokenRequestHandler> requestHandlers = null,
        bool skipOptionalSteps = false,
        string failureReason = null,
        bool? twoFactorRequired = null)
    {
        var userStore = new Mock<IUserStore<ApplicationUser>>();
        var userManager = new Mock<UserManager<ApplicationUser>>(userStore.Object, null, null, null, null, null, null, null, null);

        var contextAccessor = new Mock<IHttpContextAccessor>();
        var claimsFactory = new Mock<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var identityOptions = Options.Create(new IdentityOptions());
        var logger = new Mock<ILogger<SignInManager<ApplicationUser>>>();
        var schemes = new Mock<IAuthenticationSchemeProvider>();
        var confirmation = new Mock<IUserConfirmation<ApplicationUser>>();

        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object, contextAccessor.Object, claimsFactory.Object, identityOptions, logger.Object, schemes.Object, confirmation.Object);
        signInManager.Object.UserManager = userManager.Object;

        // Answers come from the user: a confirmed email lets them sign in, as with SignInOptions.RequireConfirmedEmail.
        signInManager
            .Setup(x => x.CanSignInAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser user) => user.EmailConfirmed);
        signInManager
            .Setup(x => x.CreateUserPrincipalAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync(new ClaimsPrincipal(new ClaimsIdentity()));
        userManager
            .Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync(IdentityResult.Success);

        var eventPublisher = new Mock<IEventPublisher>();

        var challengeResult = new BadRequestObjectResult("challenge");
        var twoFactorSignInService = new Mock<ITwoFactorSignInService>();
        twoFactorSignInService
            .Setup(x => x.IsTwoFactorRequiredAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser user) => user.TwoFactorEnabled);
        twoFactorSignInService
            .Setup(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()))
            .Callback<TokenRequestContext>(x => x.FailureReason = SignInFailureReason.RequiresTwoFactor)
            .ReturnsAsync(challengeResult);

        var handler = new TestGrantHandler(
            validationResult,
            failureReason,
            skipOptionalSteps,
            twoFactorRequired,
            signInManager.Object,
            identityOptions,
            requestValidators ?? [],
            claimProviders ?? [],
            requestHandlers ?? [],
            eventPublisher.Object,
            twoFactorSignInService.Object);

        var requestContext = new TokenRequestContext
        {
            AuthenticationScheme = "test-scheme",
            Request = new OpenIddictRequest { GrantType = _grantType },
            Properties = new AuthenticationProperties(),
        };

        return new TestContext(handler, requestContext, signInManager, userManager, eventPublisher, twoFactorSignInService, challengeResult);
    }

    private sealed record TestContext(
        TestGrantHandler Handler,
        TokenRequestContext RequestContext,
        Mock<SignInManager<ApplicationUser>> SignInManager,
        Mock<UserManager<ApplicationUser>> UserManager,
        Mock<IEventPublisher> EventPublisher,
        Mock<ITwoFactorSignInService> TwoFactorSignInService,
        ActionResult ChallengeResult);

    private sealed class TestGrantHandler : GrantTypeHandlerBase
    {
        private readonly GrantValidationResult _validationResult;
        private readonly string _failureReason;
        private readonly bool _skipOptionalSteps;
        private readonly bool? _twoFactorRequired;

        public TestGrantHandler(
            GrantValidationResult validationResult,
            string failureReason,
            bool skipOptionalSteps,
            bool? twoFactorRequired,
            SignInManager<ApplicationUser> signInManager,
            IOptions<IdentityOptions> identityOptions,
            IEnumerable<ITokenRequestValidator> requestValidators,
            IEnumerable<ITokenClaimProvider> claimProviders,
            IEnumerable<ITokenRequestHandler> requestHandlers,
            IEventPublisher eventPublisher,
            ITwoFactorSignInService twoFactorSignInService)
            : base(signInManager, identityOptions, requestValidators, claimProviders, requestHandlers, eventPublisher, twoFactorSignInService)
        {
            _validationResult = validationResult;
            _failureReason = failureReason;
            _skipOptionalSteps = skipOptionalSteps;
            _twoFactorRequired = twoFactorRequired;
        }

        public override string GrantType => _grantType;

        protected override string SignInType => _signInType;

        protected override Task<GrantValidationResult> ValidateGrantAsync(TokenRequestContext context)
        {
            context.FailureReason = _failureReason;

            return Task.FromResult(_validationResult);
        }

        // Simulates a grant (e.g. impersonation) that skips these steps entirely.
        protected override Task<bool> CanSignInAsync(TokenRequestContext context)
        {
            return _skipOptionalSteps ? Task.FromResult(true) : base.CanSignInAsync(context);
        }

        protected override Task<TokenResponse> UpdateLastLoginAsync(TokenRequestContext context)
        {
            return _skipOptionalSteps ? Task.FromResult<TokenResponse>(null) : base.UpdateLastLoginAsync(context);
        }

        // Simulates a grant (e.g. OTP) whose credential is strong enough on its own.
        protected override Task<bool> IsTwoFactorRequiredAsync(TokenRequestContext context)
        {
            return _twoFactorRequired.HasValue ? Task.FromResult(_twoFactorRequired.Value) : base.IsTwoFactorRequiredAsync(context);
        }

        protected override Task BeforeSignInAsync(TokenRequestContext context)
        {
            return _skipOptionalSteps ? Task.CompletedTask : base.BeforeSignInAsync(context);
        }

        protected override Task AfterSignInAsync(TokenRequestContext context)
        {
            return _skipOptionalSteps ? Task.CompletedTask : base.AfterSignInAsync(context);
        }
    }
}
