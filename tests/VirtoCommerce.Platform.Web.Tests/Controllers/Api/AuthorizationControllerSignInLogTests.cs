using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.Core;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.ExternalSignIn;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Model.OpenIddict;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.Platform.Security.OpenIddict.ClientRegistration;
using VirtoCommerce.Platform.Web.Controllers.Api;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api;

/// <summary>
/// Covers what the token endpoint records for audit. These tests assert only on published
/// <see cref="UserSignInAttemptEvent"/>s — the authentication logic itself is deliberately unchanged.
/// </summary>
public class AuthorizationControllerSignInLogTests
{
    private readonly List<UserSignInAttemptEvent> _published = [];
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<SignInManager<ApplicationUser>> _signInManager;
    private const string Password = "secret";
    private const string McpResource = "https://platform.example.com/admin/mcp";
    private readonly ApplicationUser _buyer = new() { Id = "user-1", UserName = "buyer@test.com", StoreId = "B2B-store" };
    private readonly ApplicationUser _twoFactorBuyer = new() { Id = "user-2", UserName = "mfa-buyer@test.com", StoreId = "B2B-store", TwoFactorEnabled = true };
    private readonly Mock<IAuthorizationService> _authorizationService = new();
    private readonly Mock<IOpenIddictAuthorizationManager> _authorizationManager = new();
    private readonly Mock<OpenIddictApplicationManager<VirtoOpenIddictEntityFrameworkCoreApplication>> _applicationManager;

    public AuthorizationControllerSignInLogTests()
    {
        // Only FindByClientIdAsync, GetIdAsync and GetPropertiesAsync are exercised, and all are overridden below, so
        // the cache and store are never reached - they exist because the base constructor rejects nulls.
        _applicationManager = new Mock<OpenIddictApplicationManager<VirtoOpenIddictEntityFrameworkCoreApplication>>(
            Mock.Of<IOpenIddictApplicationCache<VirtoOpenIddictEntityFrameworkCoreApplication>>(),
            NullLogger<OpenIddictApplicationManager<VirtoOpenIddictEntityFrameworkCoreApplication>>.Instance,
            Mock.Of<IOptionsMonitor<OpenIddictCoreOptions>>(x => x.CurrentValue == new OpenIddictCoreOptions()),
            Mock.Of<IOpenIddictApplicationStore<VirtoOpenIddictEntityFrameworkCoreApplication>>());

        var application = new VirtoOpenIddictEntityFrameworkCoreApplication { Id = "app-1" };

        // Faithful to OpenIddict: FindByClientIdAsync calls ArgumentException.ThrowIfNullOrEmpty and
        // throws on a missing identifier rather than returning null. A mock that quietly answered any
        // string is why a token request with no client_id reached production as a 500.
        _applicationManager
            .Setup(x => x.FindByClientIdAsync(It.Is<string>(s => string.IsNullOrEmpty(s)), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ArgumentNullException("identifier"));
        _applicationManager
            .Setup(x => x.FindByClientIdAsync(It.Is<string>(s => !string.IsNullOrEmpty(s)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _applicationManager
            .Setup(x => x.GetIdAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("app-1");
        _applicationManager
            .Setup(x => x.GetPropertiesAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ImmutableDictionary<string, JsonElement>.Empty);

        var authorization = new object();

        _authorizationManager
            .Setup(x => x.CreateAsync(
                It.IsAny<ClaimsPrincipal>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<ImmutableArray<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(authorization);
        _authorizationManager
            .Setup(x => x.GetIdAsync(authorization, It.IsAny<CancellationToken>()))
            .ReturnsAsync("auth-1");

        _eventPublisher
            .Setup(x => x.Publish(It.IsAny<UserSignInAttemptEvent>(), It.IsAny<CancellationToken>()))
            .Callback<UserSignInAttemptEvent, CancellationToken>((e, _) => _published.Add(e))
            .Returns(Task.CompletedTask);

        _userManager = new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);

        _userManager
            .Setup(x => x.IsLockedOutAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser u) => u.LockoutEnabled && u.LockoutEnd >= DateTimeOffset.UtcNow);

        _signInManager = new Mock<SignInManager<ApplicationUser>>(
            _userManager.Object,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            null, null, null, null);

        _signInManager
            .Setup(x => x.CreateUserPrincipalAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser u) => new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, u.Id ?? "x")], "test")));

        // Password sign-ins are answered from the test users: their name, the password and their own two-factor flag.
        _userManager
            .Setup(x => x.FindByNameAsync(It.IsAny<string>()))
            .ReturnsAsync((string userName) => new[] { _buyer, _twoFactorBuyer }.FirstOrDefault(x => x.UserName == userName));
        _userManager
            .Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync(IdentityResult.Success);
        _userManager
            .Setup(x => x.HasPasswordAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync(true);
        _userManager
            .SetupGet(x => x.SupportsUserTwoFactor)
            .Returns(true);
        _userManager
            .Setup(x => x.GetTwoFactorEnabledAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser user) => user.TwoFactorEnabled);
        _userManager
            .Setup(x => x.GetValidTwoFactorProvidersAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync([TokenOptions.DefaultEmailProvider]);
        _signInManager
            .Setup(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((ApplicationUser _, string password, bool _) => password == Password
                ? Microsoft.AspNetCore.Identity.SignInResult.Success
                : Microsoft.AspNetCore.Identity.SignInResult.Failed);
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_PublishesImpersonationWithOperatorIdentity()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };
        var target = new ApplicationUser
        {
            Id = "user-1",
            UserName = "b2badmin@test.com",
            StoreId = "B2B-store",
            MemberId = "member-1",
        };

        var controller = CreateController(operatorUser, permitted: true, targetUserId: "user-1", target: target);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.SignInType.Should().Be(SignInType.Impersonation);
        attempt.Succeeded.Should().BeTrue();
        attempt.UserId.Should().Be("user-1");
        attempt.UserName.Should().Be("b2badmin@test.com");
        attempt.OperatorUserId.Should().Be("op-1");
        attempt.OperatorUserName.Should().Be("support@virtocommerce.com");
        attempt.StoreId.Should().Be("B2B-store");
        attempt.MemberId.Should().Be("member-1");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_WithoutPermission_PublishesForbidden()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "nosy@test.com" };

        var controller = CreateController(operatorUser, permitted: false, targetUserId: "user-1", target: null);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.Forbidden);
        attempt.SignInType.Should().Be(SignInType.Impersonation);
        attempt.OperatorUserName.Should().Be("nosy@test.com");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_TargetNotFound_PublishesUserNotFound()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };

        var controller = CreateController(operatorUser, permitted: true, targetUserId: "ghost", target: null);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.UserNotFound);
        attempt.OperatorUserId.Should().Be("op-1");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_NoUserId_PublishesRevert()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };

        // No user_id parameter means "revert to the operator", and FindByIdAsync resolves the operator.
        var controller = CreateController(operatorUser, permitted: true, targetUserId: null, target: operatorUser);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.SignInType.Should().Be(SignInType.ImpersonationRevert);
        attempt.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_Revert_NamesTheCustomerAndTheRealOperator()
    {
        // The live shape of a revert: the request is authenticated as the customer, and the operator
        // only exists in the claims the impersonation grant attached.
        var customer = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };

        var controller = CreateController(customer, permitted: true, targetUserId: null, target: operatorUser,
            principalClaims:
            [
                new Claim(PlatformConstants.Security.Claims.OperatorUserId, "op-1"),
                new Claim(PlatformConstants.Security.Claims.OperatorUserName, "support@virtocommerce.com"),
            ]);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.SignInType.Should().Be(SignInType.ImpersonationRevert);

        // The row is about the customer being left, driven by the operator. Reading the operator after
        // the revert branch cleared it used to invert both columns: the operator was recorded as the
        // user and the customer as their own operator.
        attempt.UserId.Should().Be("user-1");
        attempt.UserName.Should().Be("b2badmin@test.com");
        attempt.OperatorUserId.Should().Be("op-1");
        attempt.OperatorUserName.Should().Be("support@virtocommerce.com");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_WithoutClientId_StillGrantsAndRecords()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };
        var target = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };

        // The storefront's impersonate call carries no client_id at all:
        //   grant_type=impersonate&scope=offline_access&user_id=...
        // Resolving an application from a null identifier threw, and the whole grant answered 500.
        var controller = CreateController(operatorUser, permitted: true, targetUserId: "user-1", target: target,
            scope: OpenIddictConstants.Scopes.OfflineAccess, clientId: null);

        var result = await controller.Exchange();

        result.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeTrue();
        attempt.UserId.Should().Be("user-1");
        attempt.OperatorUserId.Should().Be("op-1");

        // Without a client there is no application to hang an authorization on, so the row simply
        // carries no session id rather than failing the sign-in.
        attempt.SessionId.Should().BeNull();
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_Unauthenticated_PublishesForbidden()
    {
        var controller = CreateController(currentUser: null, permitted: false, targetUserId: "user-1", target: null);

        await controller.Exchange();

        // No operator to name, but a call to the impersonate grant with no session at all is exactly
        // what an audit trail exists to surface.
        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.Forbidden);
        attempt.SignInType.Should().Be(SignInType.Impersonation);
        attempt.UserId.Should().Be("user-1");
        attempt.OperatorUserId.Should().BeNull();
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_ValidatorRejects_PublishesNotAllowed()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };
        var target = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };

        var controller = CreateController(operatorUser, permitted: true, targetUserId: "user-1", target: target,
            validators: [RejectingValidator("Password expired")]);

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.NotAllowed);
        attempt.UserId.Should().Be("user-1");
        attempt.OperatorUserId.Should().Be("op-1");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_TargetLockedOut_PublishesLockedOut()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };

        var target = new ApplicationUser
        {
            Id = "user-1",
            UserName = "b2badmin@test.com",
            LockoutEnabled = true,
            LockoutEnd = DateTime.MaxValue.ToUniversalTime(),
        };

        var controller = CreateController(operatorUser, permitted: true, targetUserId: "user-1", target: target);

        var result = await controller.Exchange();

        result.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>()
            .Which.Code.Should().Be("user_is_locked_out");

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.LockedOut);
        attempt.UserId.Should().Be("user-1");
        attempt.OperatorUserId.Should().Be("op-1");
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_PublishesTheSessionIdOfTheAuthorizationItCreates()
    {
        var operatorUser = new ApplicationUser { Id = "op-1", UserName = "support@virtocommerce.com" };
        var target = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };

        var controller = CreateController(operatorUser, permitted: true, targetUserId: "user-1", target: target,
            // offline_access is what makes this a session Active Sessions can list.
            scope: OpenIddictConstants.Scopes.OfflineAccess);

        await controller.Exchange();

        // OpenIddict only assigns an authorization id while it processes the SignIn result, so reading
        // it off the freshly built ticket - as this used to - always produced null, and the Active
        // Sessions join never matched a single impersonation row.
        _published.Should().ContainSingle().Which.SessionId.Should().Be("auth-1");
    }

    [Fact]
    public async Task Exchange_PasswordGrant_UnknownUser_PublishesUserNotFound()
    {
        _userManager.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);
        _userManager.Setup(x => x.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((ApplicationUser)null);

        var controller = BuildController(new OpenIddictRequest
        {
            GrantType = OpenIddictConstants.GrantTypes.Password,
            Username = "ghost@test.com",
            Password = "whatever",
            ClientId = "frontend",
        });

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.UserName.Should().Be("ghost@test.com");
        attempt.UserId.Should().BeNull();
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.UserNotFound);
        attempt.SignInType.Should().Be(SignInType.Password);
        attempt.ClientId.Should().Be("frontend");
    }

    [Fact]
    public async Task Exchange_PasswordGrant_ValidatorRejects_PublishesNotAllowedNotInvalidPassword()
    {
        var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
        _userManager.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(user);
        _signInManager
            .Setup(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        var controller = BuildController(
            new OpenIddictRequest
            {
                GrantType = OpenIddictConstants.GrantTypes.Password,
                Username = "b2badmin@test.com",
                Password = "right",
                ClientId = "frontend",
            },
            validators: [RejectingValidator("Password expired")]);

        await controller.Exchange();

        // The password itself was accepted - something after the check rejected the request. Recording
        // that as a bad password sends an administrator hunting a credential-stuffing run that never
        // happened, and hides the real cause.
        _published.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.NotAllowed);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_Success_PublishesSucceededAttemptWithStore()
    {
        var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com", StoreId = "B2B-store" };
        _userManager.Setup(x => x.FindByNameAsync(It.IsAny<string>())).ReturnsAsync(user);
        _userManager.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(IdentityResult.Success);
        _signInManager
            .Setup(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        var controller = BuildController(new OpenIddictRequest
        {
            GrantType = OpenIddictConstants.GrantTypes.Password,
            Username = "b2badmin@test.com",
            Password = "right",
            ClientId = "frontend",
        });

        await controller.Exchange();

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeTrue();
        attempt.UserId.Should().Be("user-1");
        attempt.StoreId.Should().Be("B2B-store");
        attempt.SignInType.Should().Be(SignInType.Password);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_TwoFactorRequired_ReturnsChallengeInsteadOfTokens()
    {
        // Arrange
        var challengeResult = new BadRequestObjectResult("challenge");
        TokenRequestContext challengedContext = null;
        var handler = new Mock<ITwoFactorSignInHandler>();
        handler
            .Setup(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()))
            .Callback<TokenRequestContext>(context => challengedContext = context)
            .ReturnsAsync(challengeResult);
        var controller = BuildController(PasswordRequest(_twoFactorBuyer), twoFactorSignInHandlers: [handler.Object]);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeSameAs(challengeResult);
        challengedContext.User.Id.Should().Be(_twoFactorBuyer.Id);
        challengedContext.SignInResult.Succeeded.Should().BeTrue();
        challengedContext.DelayedResponse.Should().NotBeNull();
        _userManager.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.UserId.Should().Be(_twoFactorBuyer.Id);
        attempt.FailureReason.Should().Be(SignInFailureReason.RequiresTwoFactor);
        attempt.SignInType.Should().Be(SignInType.Password);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_TwoFactorChallengeSetsFailureReason_PublishesThatReason()
    {
        // Arrange
        var handler = CreateTwoFactorSignInHandler(new BadRequestResult(), failureReason: "CustomReason");
        var controller = BuildController(PasswordRequest(_twoFactorBuyer), twoFactorSignInHandlers: [handler.Object]);

        // Act
        await controller.Exchange();

        // Assert
        _published.Should().ContainSingle().Which.FailureReason.Should().Be("CustomReason");
    }

    [Fact]
    public async Task Exchange_PasswordGrant_TwoFactorNotRequired_IssuesTokens()
    {
        // Arrange
        var handler = CreateTwoFactorSignInHandler(new BadRequestResult());
        var controller = BuildController(PasswordRequest(_buyer), twoFactorSignInHandlers: [handler.Object]);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>();
        handler.Verify(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        _published.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Exchange_PasswordGrant_TwoFactorRequiredWithoutHandler_RefusesSignIn()
    {
        // Arrange
        var controller = BuildController(PasswordRequest(_twoFactorBuyer));

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequest.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("two_factor_unavailable");
        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.FailureReason.Should().Be(SignInFailureReason.TwoFactorUnavailable);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_TwoFactorRequired_ChallengesBeforeTheValidators()
    {
        // Arrange
        var challengeResult = new BadRequestObjectResult("challenge");
        var handler = CreateTwoFactorSignInHandler(challengeResult);
        var validator = new Mock<ITokenRequestValidator>();
        var controller = BuildController(PasswordRequest(_twoFactorBuyer), validators: [validator.Object], twoFactorSignInHandlers: [handler.Object]);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeSameAs(challengeResult);
        validator.Verify(x => x.ValidateAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        _published.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.RequiresTwoFactor);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_WrongPassword_RefusesWithoutStartingTwoFactor()
    {
        // Arrange
        var handler = CreateTwoFactorSignInHandler(new BadRequestResult());
        var controller = BuildController(PasswordRequest(_twoFactorBuyer, password: "wrong"), twoFactorSignInHandlers: [handler.Object]);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        var badRequest = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequest.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("login_failed");
        handler.Verify(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        _published.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.InvalidPassword);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_SeveralTwoFactorHandlers_UsesTheLastRegistered()
    {
        // Arrange
        var firstHandler = CreateTwoFactorSignInHandler(new BadRequestObjectResult("first"));
        var lastHandler = CreateTwoFactorSignInHandler(new BadRequestObjectResult("last"));
        var controller = BuildController(PasswordRequest(_twoFactorBuyer), twoFactorSignInHandlers: [firstHandler.Object, lastHandler.Object]);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().Be("last");
        firstHandler.Verify(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()), Times.Never);
    }

    #region Account sign-in methods (VCST-7360)

    [Theory]
    [InlineData(SignInFailureReason.SignInMethodDisabled)]
    [InlineData(SignInFailureReason.SignInMethodDisabledByDefault)]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledForUser_RefusesWithoutCheckingThePassword(string denialReason)
    {
        // Arrange
        var controller = BuildController(PasswordRequest(_buyer));
        SetPasswordSignInMethod(controller, denialReason);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        // Without detailed errors the answer is the same as for a wrong password.
        actionResult.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("login_failed");
        _signInManager.Verify(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        _userManager.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);

        var attempt = _published.Should().ContainSingle().Subject;
        attempt.Succeeded.Should().BeFalse();
        attempt.UserId.Should().Be(_buyer.Id);
        attempt.FailureReason.Should().Be(denialReason);
        attempt.SignInType.Should().Be(SignInType.Password);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledWithDetailedErrors_ReturnsSignInMethodDisabled()
    {
        // Arrange
        // Only a caller who gives the right password learns that the method is disabled
        var controller = BuildController(PasswordRequest(_buyer, password: "right"),
            passwordLoginOptions: new PasswordLoginOptions { Enabled = true, DetailedErrors = true });
        SetPasswordSignInMethod(controller, SignInFailureReason.SignInMethodDisabled);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(_buyer, "right", true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("sign_in_method_disabled");
        _published.Should().ContainSingle().Which.Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledWithDetailedErrorsAndWrongPassword_CountsTheFailure()
    {
        // Arrange
        // Without the right password, detailed errors do not tell that the account exists and its password sign-in is off.
        // The password is checked as on any sign-in: a wrong one counts toward the lockout, so it cannot be guessed freely.
        var controller = BuildController(PasswordRequest(_buyer, password: "wrong"),
            passwordLoginOptions: new PasswordLoginOptions { Enabled = true, DetailedErrors = true });
        SetPasswordSignInMethod(controller, SignInFailureReason.SignInMethodDisabled);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(_buyer, "wrong", true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("login_failed");
        _signInManager.Verify(x => x.CheckPasswordSignInAsync(_buyer, "wrong", true), Times.Once);
        _userManager.Verify(x => x.CheckPasswordAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()), Times.Never);
    }

    // VCST-7360 QA: turning Password off removes the password, so every check of it fails; counting those would let anyone
    // who knows the user name lock the account out, its SSO, OTP and passkey sign-ins included
    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledWithDetailedErrorsAndNoPassword_DoesNotCountTheFailure()
    {
        // Arrange
        var controller = BuildController(PasswordRequest(_buyer, password: "any"),
            passwordLoginOptions: new PasswordLoginOptions { Enabled = true, DetailedErrors = true });
        SetPasswordSignInMethod(controller, SignInFailureReason.SignInMethodDisabled);
        _userManager.Setup(x => x.HasPasswordAsync(_buyer)).ReturnsAsync(false);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("login_failed");
        _signInManager.Verify(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
        _userManager.Verify(x => x.AccessFailedAsync(It.IsAny<ApplicationUser>()), Times.Never);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledWithDetailedErrorsAndLockedOut_ReturnsTheLockout()
    {
        // Arrange
        // A locked-out account does not confirm its password, even the right one
        var controller = BuildController(PasswordRequest(_buyer, password: "right"),
            passwordLoginOptions: new PasswordLoginOptions { Enabled = true, DetailedErrors = true });
        SetPasswordSignInMethod(controller, SignInFailureReason.SignInMethodDisabled);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(_buyer, "right", true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);
        _userManager.Setup(x => x.CheckPasswordAsync(_buyer, "right")).ReturnsAsync(true);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be(SecurityErrorDescriber.GetLockoutError(_buyer).Code);
    }

    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodEnabledForUser_IssuesTokens()
    {
        // Arrange
        var controller = BuildController(PasswordRequest(_buyer));
        var validator = SetPasswordSignInMethod(controller, denialReason: null);

        // Act
        var actionResult = await controller.Exchange();

        // Assert
        actionResult.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>();
        validator.Verify(x => x.GetDenialReasonAsync(_buyer, "Password"), Times.Once);
        _published.Should().ContainSingle().Which.Succeeded.Should().BeTrue();
    }

    [Fact]
    public async Task Exchange_PasswordGrant_PasswordMethodDisabledButWrongPassword_StillReportsTheDisabledMethod()
    {
        // Arrange
        // The method check comes first: a wrong password of a user who may not use passwords is not counted as a failure.
        var controller = BuildController(PasswordRequest(_buyer, password: "wrong"));
        SetPasswordSignInMethod(controller, SignInFailureReason.SignInMethodDisabled);

        // Act
        await controller.Exchange();

        // Assert
        _published.Should().ContainSingle().Which.FailureReason.Should().Be(SignInFailureReason.SignInMethodDisabled);
        _signInManager.Verify(x => x.CheckPasswordSignInAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>(), It.IsAny<bool>()), Times.Never);
    }

    /// <summary>
    /// Registers in the request services a sign-in method validator that refuses the Password method with the reason
    /// (allows it when the reason is null).
    /// </summary>
    private static Mock<IUserSignInMethodValidator> SetPasswordSignInMethod(AuthorizationController controller, string denialReason)
    {
        var validator = new Mock<IUserSignInMethodValidator> { CallBase = true };
        validator
            .Setup(x => x.IsAllowedAsync(It.IsAny<ApplicationUser>(), It.IsAny<string>()))
            .ReturnsAsync(denialReason == null);
        validator
            .Setup(x => x.GetDenialReasonAsync(It.IsAny<ApplicationUser>(), "Password"))
            .ReturnsAsync(denialReason);

        controller.ControllerContext.HttpContext.RequestServices = new ServiceCollection()
            .AddSingleton(validator.Object)
            .BuildServiceProvider();

        return validator;
    }

    #endregion Account sign-in methods (VCST-7360)

    [Theory]
    [InlineData(false, true, true, null)]
    [InlineData(false, false, false, SignInFailureReason.Forbidden)]
    [InlineData(true, true, false, SignInFailureReason.Forbidden)]
    [InlineData(true, false, false, SignInFailureReason.Forbidden)]
    public async Task Exchange_RefreshToken_WithOperatorClaims_SucceedsOnlyWhileOperatorAllowed(bool isOperatorDeleted, bool isLoginOnBehalfAllowed, bool expectedSucceeded, string expectedFailureReason)
    {
        // Arrange
        var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
        var controller = BuildRefreshController(user, operatorUserId: "op-1", operatorUserName: "support@virtocommerce.com", isOperatorDeleted: isOperatorDeleted, isLoginOnBehalfAllowed: isLoginOnBehalfAllowed);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.Equal(expectedSucceeded, result is Microsoft.AspNetCore.Mvc.SignInResult);

        var attempt = Assert.Single(_published);
        Assert.Equal(expectedSucceeded, attempt.Succeeded);
        Assert.Equal(expectedFailureReason, attempt.FailureReason);
        Assert.Equal(SignInType.Impersonation, attempt.SignInType);
        Assert.Equal("op-1", attempt.OperatorUserId);
        Assert.Equal("support@virtocommerce.com", attempt.OperatorUserName);
    }

    [Fact]
    public async Task Exchange_RefreshToken_WithoutOperatorClaims_PublishesNothing()
    {
        var user = new ApplicationUser { Id = "user-1", UserName = "b2badmin@test.com" };
        var controller = BuildRefreshController(user, operatorUserId: null, operatorUserName: null);

        await controller.Exchange();

        // Ordinary token rotation is high volume and low value - deliberately not audited.
        _published.Should().BeEmpty();
    }

    [Fact]
    public async Task Exchange_RefreshToken_LockedOutUser_ReturnsTemporaryLockoutError()
    {
        var user = new ApplicationUser
        {
            Id = "user-1",
            UserName = "b2badmin@test.com",
            LockoutEnabled = true,
            LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(15),
        };

        var controller = BuildRefreshController(user, operatorUserId: null, operatorUserName: null);

        var result = await controller.Exchange();

        result.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>()
            .Which.Code.Should().Be("user_is_temporary_locked_out");
    }

    [Fact]
    public async Task Exchange_RefreshTokenOfSelfRegisteredClientForResourceNoLongerAllowed_ReturnsResourceNotAllowed()
    {
        // Arrange
        SetUpSelfRegisteredApplication(hasResourcePermission: false);
        var controller = BuildRefreshController(_buyer, operatorUserId: null, operatorUserName: null, tokenResources: [McpResource], requestResources: [McpResource]);

        // Act
        var result = await controller.Exchange();

        // Assert
        var response = result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<TokenResponse>().Subject;
        response.Error.Should().Be(OpenIddictConstants.Errors.InvalidGrant);
        response.Code.Should().Be("resource_not_allowed");
    }

    [Fact]
    public async Task Exchange_RefreshTokenOfSelfRegisteredClientWithoutRequestedResource_ChecksResourcesOfToken()
    {
        // Arrange
        SetUpSelfRegisteredApplication(hasResourcePermission: false);
        var controller = BuildRefreshController(_buyer, operatorUserId: null, operatorUserName: null, tokenResources: [McpResource]);

        // Act
        var result = await controller.Exchange();

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>()
            .Which.Value.Should().BeOfType<TokenResponse>()
            .Which.Code.Should().Be("resource_not_allowed");
        _applicationManager.Verify(x => x.GetPermissionsAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Exchange_RefreshTokenOfSelfRegisteredClientForAllowedResource_SignsIn()
    {
        // Arrange
        SetUpSelfRegisteredApplication(hasResourcePermission: true);
        var controller = BuildRefreshController(_buyer, operatorUserId: null, operatorUserName: null, tokenResources: [McpResource], requestResources: [McpResource]);

        // Act
        var result = await controller.Exchange();

        // Assert
        result.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>();
    }

    [Fact]
    public async Task Exchange_RefreshTokenOfAdminRegisteredClient_ResourcesAreNotChecked()
    {
        // Arrange
        var controller = BuildRefreshController(_buyer, operatorUserId: null, operatorUserName: null, tokenResources: [McpResource], requestResources: [McpResource]);

        // Act
        var result = await controller.Exchange();

        // Assert
        result.Should().BeOfType<Microsoft.AspNetCore.Mvc.SignInResult>();
        _applicationManager.Verify(x => x.GetPermissionsAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SignIn_EmptyBody_ReturnsBadRequest()
    {
        // Arrange
        var controller = BuildController(new OpenIddictRequest());

        // Act
        var result = await controller.SignIn(parameters: null);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _published.Should().BeEmpty();
    }

    private static OpenIddictRequest PasswordRequest(ApplicationUser user, string password = Password)
    {
        return new OpenIddictRequest
        {
            GrantType = OpenIddictConstants.GrantTypes.Password,
            Username = user.UserName,
            Password = password,
            ClientId = "frontend",
        };
    }

    private static Mock<ITwoFactorSignInHandler> CreateTwoFactorSignInHandler(ActionResult challengeResult, string failureReason = null)
    {
        var handler = new Mock<ITwoFactorSignInHandler>();
        handler
            .Setup(x => x.ChallengeAsync(It.IsAny<TokenRequestContext>()))
            .Callback<TokenRequestContext>(context => context.FailureReason = failureReason)
            .ReturnsAsync(challengeResult);

        return handler;
    }

    private void SetUpSelfRegisteredApplication(bool hasResourcePermission)
    {
        _applicationManager
            .Setup(x => x.GetPropertiesAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ImmutableDictionary<string, JsonElement>.Empty.Add(SelfRegisteredClientConstants.RegistrationProperty,
                JsonSerializer.SerializeToElement(SelfRegisteredClientConstants.ClientIdMetadataDocument)));
        _applicationManager
            .Setup(x => x.GetPermissionsAsync(It.IsAny<VirtoOpenIddictEntityFrameworkCoreApplication>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(hasResourcePermission ? [OpenIddictConstants.Permissions.Prefixes.Resource + McpResource] : []);
    }

    private AuthorizationController BuildRefreshController(ApplicationUser user, string operatorUserId, string operatorUserName,
        string[] tokenResources = null, string[] requestResources = null, bool isOperatorDeleted = false, bool isLoginOnBehalfAllowed = true)
    {
        _userManager.Setup(x => x.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user);
        _signInManager.Setup(x => x.CanSignInAsync(It.IsAny<ApplicationUser>())).ReturnsAsync(true);

        _userManager
            .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
            .ReturnsAsync((string id) => id == operatorUserId && !isOperatorDeleted ? new ApplicationUser { Id = operatorUserId, UserName = operatorUserName } : null);

        _authorizationService
            .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
            .ReturnsAsync(isLoginOnBehalfAllowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.Id) };
        if (operatorUserId != null)
        {
            claims.Add(new Claim(PlatformConstants.Security.Claims.OperatorUserId, operatorUserId));
            claims.Add(new Claim(PlatformConstants.Security.Claims.OperatorUserName, operatorUserName));
        }

        var refreshPrincipal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        if (tokenResources != null)
        {
            refreshPrincipal.SetResources(tokenResources);
        }

        var authService = new Mock<IAuthenticationService>();
        authService
            .Setup(x => x.AuthenticateAsync(It.IsAny<HttpContext>(), It.IsAny<string>()))
            .ReturnsAsync(AuthenticateResult.Success(
                new AuthenticationTicket(refreshPrincipal, new AuthenticationProperties(), "test")));

        var services = new ServiceCollection();
        services.AddSingleton(authService.Object);

        var controller = BuildController(new OpenIddictRequest
        {
            GrantType = OpenIddictConstants.GrantTypes.RefreshToken,
            ClientId = "frontend",
            Resources = requestResources?.ToImmutableArray(),
        });

        controller.ControllerContext.HttpContext.RequestServices = services.BuildServiceProvider();

        return controller;
    }

    /// <summary>
    /// A token request validator that always rejects, standing in for the password-expiry validator.
    /// </summary>
    private static ITokenRequestValidator RejectingValidator(string error)
    {
        var validator = new Mock<ITokenRequestValidator>();
        validator.Setup(x => x.ValidateAsync(It.IsAny<TokenRequestContext>()))
            .ReturnsAsync([new TokenResponse { Error = error }]);

        return validator.Object;
    }

    private AuthorizationController CreateController(
        ApplicationUser currentUser,
        bool permitted,
        string targetUserId,
        ApplicationUser target,
        IEnumerable<Claim> principalClaims = null,
        IEnumerable<ITokenRequestValidator> validators = null,
        string scope = null,
        string clientId = "frontend")
    {
        _userManager.Setup(x => x.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(currentUser);
        _userManager.Setup(x => x.FindByIdAsync(It.IsAny<string>())).ReturnsAsync(target);
        _userManager.Setup(x => x.GetUserIdAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser u) => u.Id);

        _authorizationService
            .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
            .ReturnsAsync(permitted ? AuthorizationResult.Success() : AuthorizationResult.Failed());

        var request = new OpenIddictRequest
        {
            GrantType = PlatformConstants.Security.GrantTypes.Impersonate,
            ClientId = clientId,
            Scope = scope,
        };

        if (targetUserId != null)
        {
            request.SetParameter("user_id", targetUserId);
        }

        return BuildController(request, principalClaims, validators);
    }

    private AuthorizationController BuildController(
        OpenIddictRequest request,
        IEnumerable<Claim> principalClaims = null,
        IEnumerable<ITokenRequestValidator> validators = null,
        IEnumerable<ITwoFactorSignInHandler> twoFactorSignInHandlers = null,
        PasswordLoginOptions passwordLoginOptions = null)
    {
        var controller = new AuthorizationController(
            applicationManager: _applicationManager.Object,
            identityOptions: Options.Create(new IdentityOptions()),
            signInManager: _signInManager.Object,
            passwordLoginOptions: Options.Create(passwordLoginOptions ?? new PasswordLoginOptions { Enabled = true }),
            eventPublisher: _eventPublisher.Object,
            requestValidators: validators ?? [],
            claimProviders: [],
            requestHandlers: [],
            grantTypeHandlers: [],
            twoFactorSignInService: new TwoFactorSignInService(_userManager.Object, [], twoFactorSignInHandlers ?? []),
            // The audited branches never touch the token manager, and the constructor only assigns
            // fields. Passing null keeps this harness off OpenIddict's internal store plumbing.
            tokenManager: null,
            authorizationService: _authorizationService.Object,
            externalSignInService: Mock.Of<IExternalSignInService>(),
            authorizationManager: _authorizationManager.Object,
            scopeManager: Mock.Of<IOpenIddictScopeManager>(),
            oauthLoginPathProvider: new OAuthLoginPathProvider(Options.Create(new Core.Security.AuthorizationOptions())));

        var claims = new List<Claim> { new(ClaimTypes.Name, "operator") };
        claims.AddRange(principalClaims ?? []);

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };

        // GetOpenIddictServerRequest() reads the request off the server transaction feature.
        httpContext.Features.Set(new OpenIddictServerAspNetCoreFeature
        {
            Transaction = new OpenIddictServerTransaction { Request = request },
        });

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return controller;
    }
}
