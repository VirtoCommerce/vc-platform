using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.ExternalSignIn;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.Platform.Web.Controllers.Api;
using Xunit;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Claims;
using static VirtoCommerce.Platform.Core.PlatformConstants.Security.GrantTypes;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api;

public class AuthorizationControllerLoginOnBehalfTests
{
    private const string _authenticationType = "test";
    private readonly List<UserSignInAttemptEvent> _publishedEvents = [];
    private readonly List<AuthorizationCall> _authorizationCalls = [];
    private readonly ApplicationUser _operatorUser = new() { Id = "operator-1", UserName = "operator@test.com" };
    private readonly ApplicationUser _impersonatedUser = new() { Id = "user-1", UserName = "user1@test.com" };
    private readonly ApplicationUser _requestedUser = new() { Id = "user-2", UserName = "user2@test.com" };
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly Mock<IAuthorizationService> _authorizationService = new();
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<SignInManager<ApplicationUser>> _signInManager;

    public AuthorizationControllerLoginOnBehalfTests()
    {
        ApplicationUser[] users = [_operatorUser, _impersonatedUser, _requestedUser];

        _userManager = new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(),
            Options.Create(new IdentityOptions()),
            Mock.Of<IPasswordHasher<ApplicationUser>>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            Mock.Of<ILookupNormalizer>(),
            new IdentityErrorDescriber(),
            Mock.Of<IServiceProvider>(),
            NullLogger<UserManager<ApplicationUser>>.Instance);

        _userManager
            .Setup(x => x.FindByIdAsync(It.IsAny<string>()))
            .ReturnsAsync((string id) => users.FirstOrDefault(x => x.Id == id));

        _signInManager = new Mock<SignInManager<ApplicationUser>>(
            _userManager.Object,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            Options.Create(new IdentityOptions()),
            NullLogger<SignInManager<ApplicationUser>>.Instance,
            Mock.Of<IAuthenticationSchemeProvider>(),
            Mock.Of<IUserConfirmation<ApplicationUser>>());

        _signInManager
            .Setup(x => x.CreateUserPrincipalAsync(It.IsAny<ApplicationUser>()))
            .ReturnsAsync((ApplicationUser user) => new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id)], _authenticationType)));

        _eventPublisher
            .Setup(x => x.Publish(It.IsAny<UserSignInAttemptEvent>(), It.IsAny<CancellationToken>()))
            .Callback<UserSignInAttemptEvent, CancellationToken>((attempt, _) => _publishedEvents.Add(attempt))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_ChecksLoginOnBehalfAgainstRequestedUser()
    {
        // Arrange
        var controller = CreateController(_operatorUser, _requestedUser.Id, permitted: true);

        // Act
        await controller.Exchange();

        // Assert
        var authorizationCall = Assert.Single(_authorizationCalls);
        var resource = Assert.IsType<ApplicationUser>(authorizationCall.Resource);
        Assert.Equal(_requestedUser.Id, resource.Id);

        var requirement = Assert.Single(authorizationCall.Requirements);
        Assert.IsType<LoginOnBehalfRequirement>(requirement);
    }

    [Fact]
    public async Task Exchange_ImpersonateGrantFromImpersonatedSession_ChecksOperatorInsteadOfImpersonatedUser()
    {
        // Arrange
        var controller = CreateController(_impersonatedUser, _requestedUser.Id, permitted: true, sessionOperator: _operatorUser);

        // Act
        await controller.Exchange();

        // Assert
        var authorizationCall = Assert.Single(_authorizationCalls);
        var resource = Assert.IsType<ApplicationUser>(authorizationCall.Resource);
        Assert.Equal(_requestedUser.Id, resource.Id);
        Assert.Equal(_operatorUser.Id, authorizationCall.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    [Fact]
    public async Task Exchange_ImpersonateGrantFromImpersonatedSession_UserNotAllowedForOperator_ReturnsForbid()
    {
        // Arrange
        var controller = CreateController(_impersonatedUser, _requestedUser.Id, permitted: false, sessionOperator: _operatorUser);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.IsType<ForbidResult>(result);

        var attempt = Assert.Single(_publishedEvents);
        Assert.False(attempt.Succeeded);
        Assert.Equal(SignInFailureReason.Forbidden, attempt.FailureReason);
        Assert.Equal(_requestedUser.Id, attempt.UserId);
        Assert.Equal(_operatorUser.Id, attempt.OperatorUserId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Exchange_ImpersonateGrantFromImpersonatedSession_OperatorDeletedOrLockedOut_ReturnsForbid(bool isOperatorDeleted)
    {
        // Arrange
        var sessionOperator = isOperatorDeleted
            ? new ApplicationUser { Id = "deleted-operator", UserName = "deleted@test.com" }
            : _operatorUser;

        _userManager
            .Setup(x => x.IsLockedOutAsync(_operatorUser))
            .ReturnsAsync(true);

        var controller = CreateController(_impersonatedUser, _requestedUser.Id, permitted: true, sessionOperator: sessionOperator);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_authorizationCalls);
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_OperatorLockedOut_ReturnsForbid()
    {
        // Arrange
        _userManager
            .Setup(x => x.IsLockedOutAsync(_operatorUser))
            .ReturnsAsync(true);

        var controller = CreateController(_operatorUser, _requestedUser.Id, permitted: true);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.IsType<ForbidResult>(result);
        Assert.Empty(_authorizationCalls);
    }

    [Fact]
    public async Task Exchange_ImpersonateGrant_UnknownUserNotAllowed_ReturnsForbid()
    {
        // Arrange
        var controller = CreateController(_operatorUser, "unknown-user", permitted: false);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.IsType<ForbidResult>(result);

        var attempt = Assert.Single(_publishedEvents);
        Assert.Equal(SignInFailureReason.Forbidden, attempt.FailureReason);
    }

    [Fact]
    public async Task Exchange_ImpersonateRevertWithoutSession_NotAllowed_PublishesRevert()
    {
        // Arrange
        var controller = CreateController(_operatorUser, requestedUserId: null, permitted: false);

        // Act
        var result = await controller.Exchange();

        // Assert
        Assert.IsType<ForbidResult>(result);

        var attempt = Assert.Single(_publishedEvents);
        Assert.Equal(SignInType.ImpersonationRevert, attempt.SignInType);
    }

    [Fact]
    public async Task Exchange_ImpersonateRevert_WithoutLoginOnBehalf_SignsInAsOperator()
    {
        // Arrange
        var controller = CreateController(_impersonatedUser, requestedUserId: null, permitted: false, sessionOperator: _operatorUser);

        // Act
        var result = await controller.Exchange();

        // Assert
        var signInResult = Assert.IsType<Microsoft.AspNetCore.Mvc.SignInResult>(result);
        Assert.Equal(_operatorUser.Id, signInResult.Principal.FindFirstValue(ClaimTypes.NameIdentifier));
    }

    private AuthorizationController CreateController(ApplicationUser currentUser, string requestedUserId, bool permitted, ApplicationUser sessionOperator = null)
    {
        var request = new OpenIddictRequest
        {
            GrantType = Impersonate,
        };

        if (requestedUserId != null)
        {
            request.SetParameter("user_id", requestedUserId);
        }

        List<Claim> claims = [new(ClaimTypes.NameIdentifier, currentUser.Id)];

        if (sessionOperator != null)
        {
            claims.Add(new Claim(OperatorUserId, sessionOperator.Id));
            claims.Add(new Claim(OperatorUserName, sessionOperator.UserName));
        }

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, _authenticationType)),
        };

        httpContext.Features.Set(new OpenIddictServerAspNetCoreFeature
        {
            Transaction = new OpenIddictServerTransaction { Request = request },
        });

        _userManager
            .Setup(x => x.GetUserAsync(It.IsAny<ClaimsPrincipal>()))
            .ReturnsAsync(currentUser);

        _authorizationService
            .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
            .Callback<ClaimsPrincipal, object, IEnumerable<IAuthorizationRequirement>>((principal, resource, requirements) =>
                _authorizationCalls.Add(new AuthorizationCall(principal, resource, requirements.ToList())))
            .ReturnsAsync(permitted ? AuthorizationResult.Success() : AuthorizationResult.Failed());

        var controller = new AuthorizationController(
            applicationManager: null,
            identityOptions: Options.Create(new IdentityOptions()),
            signInManager: _signInManager.Object,
            passwordLoginOptions: Options.Create(new PasswordLoginOptions { Enabled = true }),
            eventPublisher: _eventPublisher.Object,
            requestValidators: [],
            claimProviders: [],
            requestHandlers: [],
            grantTypeHandlers: [],
            twoFactorSignInService: Mock.Of<ITwoFactorSignInService>(),
            tokenManager: null,
            authorizationService: _authorizationService.Object,
            externalSignInService: Mock.Of<IExternalSignInService>(),
            authorizationManager: Mock.Of<IOpenIddictAuthorizationManager>(),
            scopeManager: Mock.Of<IOpenIddictScopeManager>(),
            authorizationOptions: Options.Create(new VirtoCommerce.Platform.Core.Security.AuthorizationOptions()));

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return controller;
    }

    private sealed record AuthorizationCall(ClaimsPrincipal Principal, object Resource, IReadOnlyList<IAuthorizationRequirement> Requirements);
}
