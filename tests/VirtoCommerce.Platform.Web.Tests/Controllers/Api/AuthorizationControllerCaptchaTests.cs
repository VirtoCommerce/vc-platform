using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Moq;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
using VirtoCommerce.Platform.Core.Security.SignInLog;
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
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = _grantType, ["email"] = "buyer@example.com", ["storeId"] = "B2B-store" });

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
    public async Task Exchange_TakesTheSubject_FromTheGrantHandler_NotFromAnUnrelatedUserName()
    {
        var handler = CreateHandler();
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(CaptchaCheckResult.NotRequired);
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = _grantType, Username = "decoy", ["email"] = "buyer@example.com" });

        await controller.Exchange();

        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Subject == "buyer@example.com"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Exchange_DoesNotAskTheGuard_ForRefreshTokens()
    {
        var guard = new Mock<ICaptchaGuard>(MockBehavior.Strict);
        var handler = new Mock<IGrantTypeHandler>();
        handler.SetupGet(x => x.GrantType).Returns(OpenIddictConstants.GrantTypes.RefreshToken);
        handler.Setup(x => x.HandleAsync(It.IsAny<TokenRequestContext>())).ReturnsAsync(new OkResult());
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = OpenIddictConstants.GrantTypes.RefreshToken });

        var result = await controller.Exchange();

        result.Should().BeOfType<OkResult>();
    }

    [Fact]
    public async Task Exchange_DoesNotAskTheGuard_ForAGrantType_ThatIsNotInteractive()
    {
        var guard = new Mock<ICaptchaGuard>(MockBehavior.Strict);
        var handler = new Mock<IGrantTypeHandler>();
        handler.SetupGet(x => x.GrantType).Returns("punchout");
        handler.Setup(x => x.HandleAsync(It.IsAny<TokenRequestContext>())).ReturnsAsync(new OkResult());
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest { GrantType = "punchout" });

        var result = await controller.Exchange();

        result.Should().BeOfType<OkResult>();
    }

    [Fact]
    public async Task Exchange_ChecksThePasswordGrant_ByUserName()
    {
        var guard = CreateRefusingGuard(CaptchaCheckStatus.Required);
        var controller = CreateController(CreateHandler().Object, guard.Object, new OpenIddictRequest { GrantType = OpenIddictConstants.GrantTypes.Password, Username = "admin", ["email"] = "decoy" });

        var result = await controller.Exchange();

        result.Should().BeOfType<BadRequestObjectResult>();
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Operation == "sign-in:password" && r.Subject == "admin"), It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData("Admin", OpenIddictConstants.GrantTypes.Password, false)]
    [InlineData("admin@example.com", OpenIddictConstants.GrantTypes.Password, false)]
    [InlineData("another", OpenIddictConstants.GrantTypes.Password, true)]
    [InlineData("admin", _grantType, true)]
    public async Task Exchange_SkipsTheCheck_OnlyForThePasswordOfTheSignedInUser(string login, string grantType, bool isChecked)
    {
        var guard = CreateRefusingGuard(CaptchaCheckStatus.Required);
        // The handler replaces the built-in password sign-in, which is not under test
        var controller = CreateController(CreateHandler(grantType).Object, guard.Object, new OpenIddictRequest { GrantType = grantType, Username = login, ["email"] = login });
        var claims = new IdentityOptions().ClaimsIdentity;
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(claims.UserNameClaimType, "admin"), new Claim(claims.EmailClaimType, "admin@example.com")], "cookie"));

        var result = await controller.Exchange();

        (result is BadRequestObjectResult).Should().Be(isChecked);
        guard.Verify(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>()), isChecked ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task Exchange_ReadsTheToken_FromTheFormField()
    {
        var guard = CreateRefusingGuard(CaptchaCheckStatus.Invalid);
        var controller = CreateController(CreateHandler().Object, guard.Object, new OpenIddictRequest { GrantType = _grantType });
        controller.Request.ContentType = "application/x-www-form-urlencoded";
        controller.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [CaptchaConstants.TokenParameterName] = "form-token" });

        await controller.Exchange();

        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Token == "form-token"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task SignIn_RefusesBeforeTheGrantHandler_AndReadsTheTokenFromTheParameters()
    {
        var handler = CreateHandler();
        var guard = CreateRefusingGuard(CaptchaCheckStatus.Invalid);
        var controller = CreateController(handler.Object, guard.Object, new OpenIddictRequest());

        var result = await controller.SignIn(new Dictionary<string, string>
        {
            ["grant_type"] = _grantType,
            ["email"] = "buyer@example.com",
            [CaptchaConstants.TokenParameterName] = "json-token",
        });

        result.Should().BeOfType<BadRequestObjectResult>().Which.Value.Should().BeOfType<TokenResponse>().Which.Code.Should().Be("captcha_invalid");
        handler.Verify(x => x.HandleAsync(It.IsAny<TokenRequestContext>()), Times.Never);
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Token == "json-token" && r.Subject == "buyer@example.com"), It.IsAny<CancellationToken>()));
    }

    [Theory]
    [InlineData(CaptchaCheckStatus.Required, "captcha_required")]
    [InlineData(CaptchaCheckStatus.Invalid, "captcha_invalid")]
    [InlineData(CaptchaCheckStatus.Unavailable, "captcha_unavailable")]
    public async Task Exchange_TagsTheRequestActivity_WithTheRefusal(CaptchaCheckStatus status, string expected)
    {
        var controller = CreateController(CreateHandler().Object, CreateRefusingGuard(status).Object, new OpenIddictRequest { GrantType = _grantType });
        using var activity = new Activity("request");
        controller.HttpContext.Features.Set(Mock.Of<IHttpActivityFeature>(x => x.Activity == activity));

        await controller.Exchange();

        activity.GetTagItem(SignInTelemetry.ResultTagName).Should().Be(expected);
    }

    private static Mock<ICaptchaGuard> CreateRefusingGuard(CaptchaCheckStatus status)
    {
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new CaptchaCheckResult { Status = status });
        return guard;
    }

    private static Mock<IInteractiveGrantTypeHandler> CreateHandler(string grantType = _grantType)
    {
        var handler = new Mock<IInteractiveGrantTypeHandler>();
        handler.Setup(x => x.GetSignInSubject(It.IsAny<OpenIddictRequest>())).Returns((OpenIddictRequest request) => (string)request["email"]);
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
