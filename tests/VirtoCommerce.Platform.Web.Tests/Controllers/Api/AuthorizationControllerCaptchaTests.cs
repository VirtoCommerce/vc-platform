using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.Platform.Web.Controllers.Api;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api;

public class AuthorizationControllerCaptchaTests
{
    private const string _grantType = "otp_email";

    [Fact]
    public async Task Exchange_RefusesBeforeTheGrantHandler_When_GuardAsksForCaptcha()
    {
        var handler = CreateHandler();
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CaptchaCheckResult { Status = CaptchaCheckStatus.Required, Provider = "Turnstile", SiteKey = "site-key" });
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = _grantType, Username = "buyer@example.com", ["storeId"] = "B2B-store" });

        var result = await controller.Exchange();

        var badRequest = result.Should().BeOfType<BadRequestObjectResult>().Subject;
        var response = badRequest.Value.Should().BeOfType<TokenResponse>().Subject;
        response.Code.Should().Be("captcha_required");
        response.Captcha.Provider.Should().Be("Turnstile");
        response.Captcha.SiteKey.Should().Be("site-key");
        controller.Response.Headers[CaptchaConstants.ResultHeaderName].ToString().Should().Be("required");
        handler.Verify(x => x.HandleAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r =>
            r.Operation == "sign-in:otp_email" && r.ScopeType == "Store" && r.ScopeId == "B2B-store" && r.Subject == "buyer@example.com"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Exchange_PassesTheHeaderToken_When_TheRequestHasOne()
    {
        var handler = CreateHandler();
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new CaptchaCheckResult { Status = CaptchaCheckStatus.Passed });
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = _grantType });
        controller.Request.Headers[CaptchaConstants.TokenHeaderName] = "token-1";

        var result = await controller.Exchange();

        result.Should().BeOfType<OkResult>();
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Token == "token-1" && r.ScopeType == null), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Exchange_UsesTheEmailAsSubject_When_TheRequestHasNoUserName()
    {
        var handler = CreateHandler();
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(CaptchaCheckResult.NotRequired);
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = _grantType, ["email"] = "buyer@example.com" });

        await controller.Exchange();

        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Subject == "buyer@example.com"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Exchange_DoesNotAskTheGuard_ForRefreshTokens()
    {
        var guard = new Mock<ICaptchaGuard>(MockBehavior.Strict);
        var handler = CreateHandler(OpenIddictConstants.GrantTypes.RefreshToken);
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = OpenIddictConstants.GrantTypes.RefreshToken });

        var result = await controller.Exchange();

        result.Should().BeOfType<OkResult>();
    }

    private static Mock<IGrantTypeHandler> CreateHandler(string grantType = _grantType)
    {
        var handler = new Mock<IGrantTypeHandler>();
        handler.SetupGet(x => x.GrantType).Returns(grantType);
        handler.Setup(x => x.HandleAsync(It.IsAny<TokenRequestContext>())).ReturnsAsync(new OkResult());
        return handler;
    }

    private static AuthorizationController CreateController(IGrantTypeHandler grantTypeHandler, ICaptchaGuard guard, OpenIddictRequest request)
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(Mock.Of<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        var signInManager = new Mock<SignInManager<ApplicationUser>>(userManager.Object, Mock.Of<IHttpContextAccessor>(), Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(), null, null, null, null);

        var controller = new AuthorizationController(
            applicationManager: null,
            identityOptions: Options.Create(new IdentityOptions()),
            signInManager: signInManager.Object,
            passwordLoginOptions: Options.Create(new PasswordLoginOptions()),
            eventPublisher: null,
            requestValidators: [],
            claimProviders: [],
            requestHandlers: [],
            grantTypeHandlers: [grantTypeHandler],
            twoFactorSignInService: null,
            tokenManager: null,
            authorizationService: null,
            externalSignInService: null,
            authorizationManager: null,
            scopeManager: null,
            oauthLoginPathProvider: new OAuthLoginPathProvider(Options.Create(new AuthorizationOptions())),
            captchaGuard: guard);

        var httpContext = new DefaultHttpContext();
        httpContext.Features.Set(new OpenIddictServerAspNetCoreFeature
        {
            Transaction = new OpenIddictServerTransaction { Request = request },
        });
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return controller;
    }
}
