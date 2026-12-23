using System;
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
    public async Task TerminateAllUserSessionsOrThrow_RevokesTokensAndAuthorizationsOfUser()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.TerminateAllUserSessionsOrThrow("user-1");

        // Assert
        _tokenManager.Verify(x => x.RevokeBySubjectAsync("user-1", It.IsAny<CancellationToken>()), Times.Once);
        _authorizationManager.Verify(x => x.RevokeBySubjectAsync("user-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task TerminateAllUserSessionsOrThrow_StoreFails_Throws()
    {
        // Arrange
        _tokenManager
            .Setup(x => x.RevokeBySubjectAsync("user-1", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException());
        var service = CreateService();

        // Act
        var act = () => service.TerminateAllUserSessionsOrThrow("user-1");

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(act);
    }

    [Fact]
    public async Task TerminateAllUserSessions_RevokeFails_DoesNotThrow()
    {
        // Arrange
        var token = new object();
        var authorization = new object();
        _tokenManager.Setup(x => x.FindBySubjectAsync("user-1", It.IsAny<CancellationToken>())).Returns(ToAsync([token]));
        _authorizationManager.Setup(x => x.FindBySubjectAsync("user-1", It.IsAny<CancellationToken>())).Returns(ToAsync([authorization]));
        _tokenManager.Setup(x => x.TryRevokeAsync(token, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _authorizationManager.Setup(x => x.TryRevokeAsync(authorization, It.IsAny<CancellationToken>())).ReturnsAsync(false);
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

    private static async IAsyncEnumerable<object> ToAsync(IEnumerable<object> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }
    }
}
