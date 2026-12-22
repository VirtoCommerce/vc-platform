using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security;
using Xunit;
using CachePlatformWebMockHelper = VirtoCommerce.Platform.Web.Tests.Cache.PlatformWebMockHelper;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// A role is cached under its normalized name: Identity finds "operator" as "Operator", so both are one cache entry, not
/// two copies of the same role that could go stale apart.
/// </summary>
public class CustomRoleManagerCacheKeyTests
{
    [Fact]
    public async Task FindByNameAsync_NameInAnotherCase_UsesTheSameCacheEntry()
    {
        var store = new Mock<IRoleStore<Role>>();
        store
            .Setup(x => x.FindByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Role { Id = "role-1", Name = "Operator", NormalizedName = "OPERATOR" });

        var roleManager = new CustomRoleManager(
            Mock.Of<IPermissionsRegistrar>(),
            CachePlatformWebMockHelper.MemoryCacheMockHelper.GetPlatformMemoryCache(),
            store.Object,
            [],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            Mock.Of<ILogger<RoleManager<Role>>>(),
            Mock.Of<IHttpContextAccessor>(),
            Options.Create(new MvcNewtonsoftJsonOptions()));

        var first = await roleManager.FindByNameAsync("Operator");
        var second = await roleManager.FindByNameAsync("operator");

        first.Name.Should().Be("Operator");
        second.Name.Should().Be("Operator");
        store.Verify(x => x.FindByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once());
    }
}
