using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Security.Services;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class UserSessionsServiceTests
{
    private readonly Mock<IOpenIddictTokenManager> _tokenManager = new();
    private readonly Mock<IOpenIddictAuthorizationManager> _authorizationManager = new();

    [Fact]
    public async Task TerminateAllUserSessions_AllRevoked_Completes()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: true, authorizationRevoked: true);
        var service = CreateService();

        // Act
        await service.TerminateAllUserSessions("user-1");

        // Assert
        _tokenManager.Verify(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TerminateAllUserSessions_RevokeFails_ThrowsAfterTryingEverything(bool tokenRevoked, bool authorizationRevoked)
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked, authorizationRevoked);
        SetupStatus(token, authorization, revoked: false);
        var service = CreateService();

        // Act
        var act = () => service.TerminateAllUserSessions("user-1");

        // Assert
        await Assert.ThrowsAsync<PlatformException>(act);
        _tokenManager.Verify(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TerminateAllUserSessions_ConcurrentRevoke_DoesNotThrowWhenAlreadyRevoked()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: false, authorizationRevoked: false);
        SetupStatus(token, authorization, revoked: true);
        var service = CreateService();

        // Act
        await service.TerminateAllUserSessions("user-1");

        // Assert
        _tokenManager.Verify(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TerminateAllUserSessions_RevokeFails_ReportsFailedOfTotal()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: false, authorizationRevoked: true);
        SetupStatus(token, authorization, revoked: false);
        var service = CreateService();

        // Act
        var exception = await Assert.ThrowsAsync<PlatformException>(() => service.TerminateAllUserSessions("user-1"));

        // Assert
        Assert.Contains("1 of 2", exception.Message);
    }

    private UserSessionsService CreateService()
    {
        return new UserSessionsService(_tokenManager.Object, _authorizationManager.Object);
    }

    private void SetupSubject(object[] tokens, object[] authorizations)
    {
        _tokenManager.Setup(x => x.FindBySubjectAsync("user-1", It.IsAny<CancellationToken>())).Returns(ToAsync(tokens));
        _authorizationManager.Setup(x => x.FindBySubjectAsync("user-1", It.IsAny<CancellationToken>())).Returns(ToAsync(authorizations));
    }

    private void SetupRevoke(object token, object authorization, bool tokenRevoked, bool authorizationRevoked)
    {
        _tokenManager.Setup(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>())).ReturnsAsync(tokenRevoked);
        _authorizationManager.Setup(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>())).ReturnsAsync(authorizationRevoked);
    }

    private void SetupStatus(object token, object authorization, bool revoked)
    {
        _tokenManager.Setup(x => x.GetIdAsync(token, It.IsAny<CancellationToken>())).ReturnsAsync("token-1");
        _tokenManager.Setup(x => x.FindByIdAsync("token-1", It.IsAny<CancellationToken>())).ReturnsAsync(token);
        _tokenManager.Setup(x => x.HasStatusAsync(token, OpenIddictConstants.Statuses.Revoked, It.IsAny<CancellationToken>())).ReturnsAsync(revoked);
        _authorizationManager.Setup(x => x.GetIdAsync(authorization, It.IsAny<CancellationToken>())).ReturnsAsync("authorization-1");
        _authorizationManager.Setup(x => x.FindByIdAsync("authorization-1", It.IsAny<CancellationToken>())).ReturnsAsync(authorization);
        _authorizationManager.Setup(x => x.HasStatusAsync(authorization, OpenIddictConstants.Statuses.Revoked, It.IsAny<CancellationToken>())).ReturnsAsync(revoked);
    }

    private static async IAsyncEnumerable<object> ToAsync(IEnumerable<object> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }
    }
}
