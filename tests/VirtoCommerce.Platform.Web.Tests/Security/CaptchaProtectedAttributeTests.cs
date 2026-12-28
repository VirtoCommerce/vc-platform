using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core.Security.Captcha;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class CaptchaProtectedAttributeTests
{
    private sealed class LoginModel
    {
        public string UserName { get; set; }
    }

    [Fact]
    public async Task Refuses_With403ProblemAndHeader_When_TokenIsInvalid()
    {
        var guard = GuardReturning(CaptchaCheckStatus.Invalid);
        var (context, executed) = CreateContext(guard.Object, new Dictionary<string, object> { ["loginOrEmail"] = "a@b.c" });

        await new CaptchaProtectedAttribute("request-password-reset") { SubjectParameter = "loginOrEmail" }
            .OnActionExecutionAsync(context, () => { executed.Value = true; return Task.FromResult<ActionExecutedContext>(null); });

        executed.Value.Should().BeFalse();
        var result = context.Result.Should().BeOfType<ObjectResult>().Subject;
        result.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        result.Value.Should().BeOfType<ProblemDetails>().Which.Extensions["code"].Should().Be(CaptchaConstants.ErrorCodes.Invalid);
        context.HttpContext.Response.Headers[CaptchaConstants.ResultHeaderName].ToString().Should().Be("invalid");
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Subject == "a@b.c" && r.Operation == "request-password-reset"), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task Refuses_With503_When_ProviderIsUnavailable()
    {
        var (context, _) = CreateContext(GuardReturning(CaptchaCheckStatus.Unavailable).Object, new Dictionary<string, object>());

        await new CaptchaProtectedAttribute("op").OnActionExecutionAsync(context, () => Task.FromResult<ActionExecutedContext>(null));

        context.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task RunsTheAction_And_ReadsBodyProperty_When_CaptchaIsNotRequired()
    {
        var guard = GuardReturning(CaptchaCheckStatus.NotRequired);
        var (context, executed) = CreateContext(guard.Object, new Dictionary<string, object> { ["request"] = new LoginModel { UserName = "admin" }, ["storeId"] = "Electronics" });

        await new CaptchaProtectedAttribute("sign-in:back-office") { SubjectParameter = "request.UserName", ScopeType = "Store", ScopeParameter = "storeId" }
            .OnActionExecutionAsync(context, () => { executed.Value = true; return Task.FromResult<ActionExecutedContext>(null); });

        executed.Value.Should().BeTrue();
        context.Result.Should().BeNull();
        guard.Verify(x => x.CheckAsync(It.Is<CaptchaRequest>(r => r.Subject == "admin" && r.ScopeId == "Electronics" && r.ScopeType == "Store"), It.IsAny<CancellationToken>()));
    }

    private static Mock<ICaptchaGuard> GuardReturning(CaptchaCheckStatus status)
    {
        var guard = new Mock<ICaptchaGuard>();
        guard.Setup(x => x.CheckAsync(It.IsAny<CaptchaRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(new CaptchaCheckResult { Status = status });
        return guard;
    }

    private static (ActionExecutingContext, StrongBox) CreateContext(ICaptchaGuard guard, IDictionary<string, object> arguments)
    {
        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(guard).BuildServiceProvider(),
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var context = new ActionExecutingContext(actionContext, [], arguments, controller: null);
        return (context, new StrongBox());
    }

    private sealed class StrongBox
    {
        public bool Value { get; set; }
    }
}
