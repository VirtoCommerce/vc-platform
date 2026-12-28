using System.Diagnostics;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Moq;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Security.SignInLog;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

public class SignInTelemetryEventHandlerTests
{
    [Theory]
    [InlineData(true, null, null)]
    [InlineData(false, SignInFailureReason.InvalidPassword, "failed")]
    [InlineData(false, SignInFailureReason.UserNotFound, "failed")]
    [InlineData(false, SignInFailureReason.RequiresTwoFactor, "mfa_required")]
    public async Task Handle_TagsTheRequestActivity_WithTheResult(bool succeeded, string reason, string expected)
    {
        using var activity = new Activity("request");
        var context = new DefaultHttpContext();
        context.Features.Set(Mock.Of<IHttpActivityFeature>(x => x.Activity == activity));

        await new SignInTelemetryEventHandler(new HttpContextAccessor { HttpContext = context })
            .Handle(new UserSignInAttemptEvent { UserName = "admin", Succeeded = succeeded, FailureReason = reason });

        activity.GetTagItem(SignInTelemetry.ResultTagName).Should().Be(expected);
    }

    [Fact]
    public async Task Handle_WithoutARequest_DoesNothing()
    {
        var act = () => new SignInTelemetryEventHandler(new HttpContextAccessor { HttpContext = null }).Handle(new UserSignInAttemptEvent());

        await act.Should().NotThrowAsync();
    }
}
