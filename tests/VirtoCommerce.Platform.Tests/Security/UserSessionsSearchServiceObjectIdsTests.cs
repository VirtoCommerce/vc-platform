using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MockQueryable;
using Moq;
using OpenIddict.Abstractions;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Security.Model.OpenIddict;
using VirtoCommerce.Platform.Security.Repositories;
using VirtoCommerce.Platform.Security.Services;
using VirtoCommerce.Platform.Security.SignInLog;
using VirtoCommerce.Testing;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

/// <summary>
/// ObjectIds limits the sessions of the user to these token ids: ending a session asks for that one session only.
/// </summary>
public class UserSessionsSearchServiceObjectIdsTests
{
    [Fact]
    public async Task SearchAsync_ObjectIds_ReturnsOnlyThoseSessions()
    {
        var service = CreateService(Token("t1"), Token("t2"), Token("t3"));

        var result = await service.SearchAsync(new UserSessionSearchCriteria { UserId = "user-1", ObjectIds = ["t2"], Take = 10 });

        result.TotalCount.Should().Be(1);
        result.Results.Should().ContainSingle().Which.Id.Should().Be("t2");
    }

    [Fact]
    public async Task SearchAsync_WithoutObjectIds_ReturnsAllSessionsOfTheUser()
    {
        var service = CreateService(Token("t1"), Token("t2"));

        var result = await service.SearchAsync(new UserSessionSearchCriteria { UserId = "user-1", Take = 10 });

        result.Results.Select(x => x.Id).Should().BeEquivalentTo("t1", "t2");
    }

    private static VirtoOpenIddictEntityFrameworkCoreToken Token(string id)
    {
        return new VirtoOpenIddictEntityFrameworkCoreToken
        {
            Id = id,
            Type = OpenIddictConstants.TokenTypeIdentifiers.RefreshToken,
            Status = OpenIddictConstants.Statuses.Valid,
            CreationDate = DateTime.UtcNow,
        };
    }

    private static UserSessionsSearchService CreateService(params VirtoOpenIddictEntityFrameworkCoreToken[] tokens)
    {
        var tokenManager = new Mock<IOpenIddictTokenManager>();
        tokenManager
            .Setup(x => x.FindBySubjectAsync("user-1", It.IsAny<CancellationToken>()))
            .Returns(tokens.Cast<object>().ToAsyncEnumerable());
        tokenManager
            .Setup(x => x.GetAuthorizationIdAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<string>((string)null));

        var repository = new Mock<ISecurityRepository>();
        repository.Setup(x => x.UserSignInLogs).Returns(new List<UserSignInLogEntity>().BuildMock());

        return new UserSessionsSearchService(tokenManager.Object, ScopedFactoryStub.Of(repository.Object));
    }
}
