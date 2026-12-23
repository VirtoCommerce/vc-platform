using System.Linq;
using System.Threading.Tasks;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security.Model.OpenIddict;

namespace VirtoCommerce.Platform.Security.Services;

public class UserSessionsService : IUserSessionsService
{
    private readonly IOpenIddictTokenManager _tokenManager;
    private readonly IOpenIddictAuthorizationManager _authorizationManager;

    public UserSessionsService(IOpenIddictTokenManager tokenManager, IOpenIddictAuthorizationManager authorizationManager)
    {
        _tokenManager = tokenManager;
        _authorizationManager = authorizationManager;
    }

    public virtual async Task TerminateUserSession(string sessionId)
    {
        var tokenObject = await _tokenManager.FindByIdAsync(sessionId);
        if (tokenObject is VirtoOpenIddictEntityFrameworkCoreToken token)
        {
            var authorizationId = await _tokenManager.GetAuthorizationIdAsync(token);

            await _tokenManager.TryRevokeAsync(token);

            if (authorizationId != null)
            {
                var validSessionsCount = await _tokenManager.FindByAuthorizationIdAsync(authorizationId)
                    .OfType<VirtoOpenIddictEntityFrameworkCoreToken>()
                    .Where(x => x.Type == OpenIddictConstants.TokenTypeIdentifiers.RefreshToken)
                    .Where(x => x.Status == OpenIddictConstants.Statuses.Valid)
                    .CountAsync();

                if (validSessionsCount == 0)
                {
                    await TerminateUserSessionGroup(authorizationId);
                }
            }
        }
    }

    public virtual async Task TerminateUserSessionGroup(string sessionGroupId)
    {
        var tokens = _tokenManager.FindByAuthorizationIdAsync(sessionGroupId);
        await foreach (var token in tokens)
        {
            await _tokenManager.TryRevokeAsync(token);
        }

        var authorization = await _authorizationManager.FindByIdAsync(sessionGroupId);
        if (authorization != null)
        {
            await _authorizationManager.TryRevokeAsync(authorization);
        }
    }

    public virtual async Task TerminateAllUserSessions(string userId)
    {
        var totalCount = 0;
        var failedCount = 0;

        var tokens = _tokenManager.FindBySubjectAsync(userId);
        await foreach (var token in tokens)
        {
            totalCount++;

            if (!await _tokenManager.TryRevokeAsync(token) && !await IsRevokedAsync(token))
            {
                failedCount++;
            }
        }

        var authorizations = _authorizationManager.FindBySubjectAsync(userId);
        await foreach (var authorization in authorizations)
        {
            totalCount++;

            if (!await _authorizationManager.TryRevokeAsync(authorization) && !await IsRevokedAuthorizationAsync(authorization))
            {
                failedCount++;
            }
        }

        if (failedCount > 0)
        {
            throw new PlatformException($"{failedCount} of {totalCount} tokens and authorizations of the user {userId} could not be revoked");
        }
    }

    public virtual async Task TerminateUserSessions(TerminateUserSessionsRequest request)
    {
        if (request.UserId.IsNullOrEmpty())
        {
            return;
        }

        if (request.ExcludedSessionGroupIds.IsNullOrEmpty())
        {
            await TerminateAllUserSessions(request.UserId);
            return;
        }

        var authorizations = await _authorizationManager.FindBySubjectAsync(request.UserId).OfType<VirtoOpenIddictEntityFrameworkCoreAuthorization>().ToListAsync();
        authorizations = authorizations.Where(x => !request.ExcludedSessionGroupIds.Contains(x.Id)).ToList();

        foreach (var authorization in authorizations)
        {
            var authorizationTokens = _tokenManager.FindByAuthorizationIdAsync(authorization.Id);
            await foreach (var token in authorizationTokens)
            {
                await _tokenManager.TryRevokeAsync(token);
            }

            await _authorizationManager.TryRevokeAsync(authorization);
        }

        // revoke any remaining tokens, except tokens from excluded session groups
        var tokens = _tokenManager.FindBySubjectAsync(request.UserId);
        await foreach (var token in tokens)
        {
            var authorizationId = await _tokenManager.GetAuthorizationIdAsync(token);
            if (!request.ExcludedSessionGroupIds.Contains(authorizationId))
            {
                await _tokenManager.TryRevokeAsync(token);
            }
        }
    }

    private async Task<bool> IsRevokedAsync(object token)
    {
        var id = await _tokenManager.GetIdAsync(token);
        var current = id == null ? null : await _tokenManager.FindByIdAsync(id);

        return current == null || await _tokenManager.HasStatusAsync(current, OpenIddictConstants.Statuses.Revoked);
    }

    private async Task<bool> IsRevokedAuthorizationAsync(object authorization)
    {
        var id = await _authorizationManager.GetIdAsync(authorization);
        var current = id == null ? null : await _authorizationManager.FindByIdAsync(id);

        return current == null || await _authorizationManager.HasStatusAsync(current, OpenIddictConstants.Statuses.Revoked);
    }
}
