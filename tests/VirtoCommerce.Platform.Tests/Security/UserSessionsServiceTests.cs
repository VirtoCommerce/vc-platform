using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Security.Services;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class UserSessionsServiceTests
{
    private readonly Mock<IOpenIddictTokenManager> _tokenManager = new();
    private readonly Mock<IOpenIddictAuthorizationManager> _authorizationManager = new();

    [Fact]
    public async Task TryTerminateAllUserSessions_AllRevoked_ReturnsTrue()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: true, authorizationRevoked: true);
        var service = CreateService();

        // Act
        var result = await service.TryTerminateAllUserSessions("user-1");

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TryTerminateAllUserSessions_RevokeFails_ReturnsFalseAfterTryingEverything(bool tokenRevoked, bool authorizationRevoked)
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked, authorizationRevoked);
        SetupStatus(token, authorization, revoked: false);
        var service = CreateService();

        // Act
        var result = await service.TryTerminateAllUserSessions("user-1");

        // Assert
        Assert.False(result);
        _tokenManager.Verify(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TryTerminateAllUserSessions_ConcurrentRevoke_ReturnsTrueWhenAlreadyRevoked()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: false, authorizationRevoked: false);
        SetupStatus(token, authorization, revoked: true);
        var service = CreateService();

        // Act
        var result = await service.TryTerminateAllUserSessions("user-1");

        // Assert
        Assert.True(result);
    }

    [Fact]
    public async Task TerminateAllUserSessions_RevokeFails_DoesNotThrow()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        SetupSubject(tokens: [token], authorizations: [authorization]);
        SetupRevoke(token, authorization, tokenRevoked: false, authorizationRevoked: false);
        SetupStatus(token, authorization, revoked: false);
        var service = CreateService();

        // Act
        await service.TerminateAllUserSessions("user-1");

        // Assert
        _tokenManager.Verify(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>()), Times.Once);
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
