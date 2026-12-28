using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security.SignInLog;

namespace VirtoCommerce.Platform.Security.SignInLog;

/// <summary>
/// Tags the request activity with the result of a failed sign-in. Every sign-in publishes the event, the grant types of modules included.
/// </summary>
public class SignInTelemetryEventHandler(IHttpContextAccessor httpContextAccessor) : IEventHandler<UserSignInAttemptEvent>
{
    public Task Handle(UserSignInAttemptEvent message)
    {
        if (!message.Succeeded)
        {
            httpContextAccessor.HttpContext.SetSignInResult(message.FailureReason == SignInFailureReason.RequiresTwoFactor
                ? SignInTelemetry.Results.MfaRequired
                : SignInTelemetry.Results.Failed);
        }

        return Task.CompletedTask;
    }
}
