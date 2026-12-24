using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// Checks the sign-in method defaults of the account types against the sign-in methods of the platform: a name that
/// matches no method is reported, and defaults that disable every method of an account type stop the platform, because
/// they would lock out every account of the type without a setting of its own.
/// </summary>
/// <remarks>
/// Runs when the host has started: the web host has run Startup.Configure by then, so the modules have registered their
/// sign-in methods and settings. An exception here fails the host start.
/// </remarks>
public sealed class SignInMethodDefaultsValidator(
    IServiceScopeFactory scopeFactory,
    IOptions<SignInMethodDefaultsOptions> options,
    ILogger<SignInMethodDefaultsValidator> logger)
    : IHostedLifecycleService
{
    public async Task StartedAsync(CancellationToken cancellationToken)
    {
        var defaults = options.Value;
        if (defaults?.AccountTypes == null || defaults.AccountTypes.Count == 0)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var signInMethodService = scope.ServiceProvider.GetRequiredService<ISignInMethodService>();
        var methodNames = (await signInMethodService.GetSignInMethodsAsync())
            .Select(x => x.Name)
            .Where(x => !string.IsNullOrEmpty(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var (accountType, methods) in defaults.AccountTypes)
        {
            foreach (var name in (methods?.Keys.ToList() ?? []).Where(x => !methodNames.Exists(m => m.EqualsIgnoreCase(x))))
            {
                logger.LogWarning("{Section}:{AccountType}:{Method} matches no sign-in method of the platform ({Methods}); the value has no effect.",
                    SignInMethodDefaultsOptions.SectionName, accountType, name, string.Join(", ", methodNames));
            }

            if (methodNames.Count > 0 && methodNames.TrueForAll(m => defaults.GetValue(accountType, m) == false))
            {
                throw new InvalidOperationException(
                    $"{SignInMethodDefaultsOptions.SectionName}:{accountType} disables every sign-in method ({string.Join(", ", methodNames)}): " +
                    "no account of the type without a setting of its own could sign in. Enable at least one method.");
            }
        }
    }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
