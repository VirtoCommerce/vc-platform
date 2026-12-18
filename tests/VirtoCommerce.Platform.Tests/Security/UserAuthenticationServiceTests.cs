using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MockQueryable;
using Moq;
using VirtoCommerce.Platform.Caching;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Domain;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security.Events;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security.Model;
using VirtoCommerce.Platform.Security.Repositories;
using VirtoCommerce.Platform.Security.SignInMethods;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class UserAuthenticationServiceTests
{
    // The cache regions are static and keyed by user id: a user per test keeps the tests apart
    private readonly string _userId = $"user-{Guid.NewGuid():N}";

    private readonly List<UserAuthenticationSchemeEntity> _rows = [];
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IEventPublisher> _eventPublisher = new();
    private readonly List<UserAuthenticationSchemesChangedEvent> _events = [];
    private int _repositoryCount;

    public UserAuthenticationServiceTests()
    {
        _eventPublisher
            .Setup(x => x.Publish(It.IsAny<UserAuthenticationSchemesChangedEvent>(), It.IsAny<CancellationToken>()))
            .Callback<UserAuthenticationSchemesChangedEvent, CancellationToken>((e, _) => _events.Add(e))
            .Returns(Task.CompletedTask);
    }

    #region GetUserSchemesAsync

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task GetUserSchemes_WithoutUserId_ReturnsNothingWithoutReadingTheStore(string userId)
    {
        var result = await CreateService().GetUserSchemesAsync(userId);

        result.Should().BeEmpty();
        _repositoryCount.Should().Be(0);
    }

    [Fact]
    public async Task GetUserSchemes_ReturnsOnlyTheSchemesOfTheUserOrderedByName()
    {
        StoreRow("OTP", isActive: true);
        StoreRow("Password", isActive: false);
        StoreRow("AzureAD", isActive: true);
        StoreRow("Password", isActive: true, userId: "another-user");

        var result = await CreateService().GetUserSchemesAsync(_userId);

        result.Select(x => x.Name).Should().Equal("AzureAD", "OTP", "Password");
        result.Should().OnlyContain(x => x.UserId == _userId);
        result.Single(x => x.Name == "Password").IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task GetUserSchemes_IsCachedUntilTheSchemesOfTheUserChange()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();

        await service.GetUserSchemesAsync(_userId);
        // A change made around the service is not seen while the cache entry lives
        _rows.Clear();
        var cached = await service.GetUserSchemesAsync(_userId);

        cached.Should().ContainSingle();
        _repositoryCount.Should().Be(1);
    }

    [Fact]
    public async Task GetUserSchemes_ReturnsCopiesThatDoNotChangeTheCache()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();

        var first = await service.GetUserSchemesAsync(_userId);
        first[0].IsActive = false;
        var second = await service.GetUserSchemesAsync(_userId);

        second[0].IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task GetUserSchemes_WithoutClone_ReturnsTheCachedSchemesForReading()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();

        var first = await service.GetUserSchemesAsync(_userId, clone: false);
        var second = await service.GetUserSchemesAsync(_userId, clone: false);
        var copy = await service.GetUserSchemesAsync(_userId);

        second.Should().BeSameAs(first);
        copy.Should().NotBeSameAs(first);
        copy[0].Should().NotBeSameAs(first[0]).And.BeEquivalentTo(first[0]);
    }

    #endregion

    #region SaveUserSchemesAsync

    [Fact]
    public async Task SaveUserSchemes_NewScheme_IsInsertedForTheUser()
    {
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Id = "client-id", Name = "Password", IsActive = false }]);

        var row = _rows.Should().ContainSingle().Subject;
        row.UserId.Should().Be(_userId);
        row.Name.Should().Be("Password");
        row.IsActive.Should().BeFalse();
        row.Id.Should().BeNull("the store assigns the id of a new row");
        _unitOfWork.Verify(x => x.CommitAsync(), Times.Once);
    }

    [Fact]
    public async Task SaveUserSchemes_StoredSchemeWithTheNameInAnotherCase_IsUpdatedNotDuplicated()
    {
        var stored = StoreRow("Password", isActive: true);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "password", IsActive = false }]);

        _rows.Should().ContainSingle().Which.Should().BeSameAs(stored);
        stored.IsActive.Should().BeFalse();
        stored.Name.Should().Be("Password");
        _unitOfWork.Verify(x => x.CommitAsync(), Times.Once);
    }

    [Fact]
    public async Task SaveUserSchemes_DoesNotTouchTheSchemesOfAnotherUser()
    {
        var otherUsers = StoreRow("Password", isActive: true, userId: "another-user");
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "Password", IsActive = false }]);

        otherUsers.IsActive.Should().BeTrue();
        _rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task SaveUserSchemes_SameNameTwice_IsSavedOnce()
    {
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId,
        [
            new UserAuthenticationScheme { Name = "OTP", IsActive = true },
            new UserAuthenticationScheme { Name = "otp", IsActive = false },
        ]);

        _rows.Should().ContainSingle().Which.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task SaveUserSchemes_NothingWithAName_ChangesNothingAndPublishesNothing()
    {
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [null, new UserAuthenticationScheme { Name = "", IsActive = true }]);

        _rows.Should().BeEmpty();
        _repositoryCount.Should().Be(0);
        _events.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task SaveUserSchemes_WithoutUserId_Throws(string userId)
    {
        var act = () => CreateService().SaveUserSchemesAsync(userId, [new UserAuthenticationScheme { Name = "Password" }]);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task SaveUserSchemes_ExpiresTheCachedSchemesOfTheUser()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();
        await service.GetUserSchemesAsync(_userId);

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "Password", IsActive = false }]);
        var result = await service.GetUserSchemesAsync(_userId);

        result.Should().ContainSingle().Which.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task SaveUserSchemes_PublishesTheSchemesOfTheUserAsStoredAfterTheChange()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "OTP", IsActive = false }]);

        var changed = _events.Should().ContainSingle().Subject;
        changed.UserId.Should().Be(_userId);
        changed.Schemes.Select(x => (x.Name, x.IsActive)).Should().Equal(("OTP", false), ("Password", true));
    }

    #endregion

    #region SaveUserSchemesAsync with methods to reset

    [Fact]
    public async Task SaveUserSchemes_Reset_RemovesTheNamedSchemesOfTheUserWhateverTheCase()
    {
        StoreRow("Password", isActive: false);
        var otp = StoreRow("OTP", isActive: true);
        var otherUsers = StoreRow("Password", isActive: false, userId: "another-user");
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [], ["password"]);

        _rows.Should().Equal(otp, otherUsers);
        _unitOfWork.Verify(x => x.CommitAsync(), Times.Once);
    }

    [Fact]
    public async Task SaveUserSchemes_Reset_ExpiresTheCacheAndPublishesTheRemainingSchemes()
    {
        StoreRow("Password", isActive: false);
        StoreRow("OTP", isActive: true);
        var service = CreateService();
        await service.GetUserSchemesAsync(_userId);

        await service.SaveUserSchemesAsync(_userId, [], ["Password"]);

        (await service.GetUserSchemesAsync(_userId)).Select(x => x.Name).Should().Equal("OTP");
        var changed = _events.Should().ContainSingle().Subject;
        changed.UserId.Should().Be(_userId);
        changed.Schemes.Select(x => x.Name).Should().Equal("OTP");
    }

    [Fact]
    public async Task SaveUserSchemes_Reset_NoStoredSchemeWithTheName_CommitsAndPublishesNothing()
    {
        StoreRow("OTP", isActive: true);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [], ["Password"]);

        _rows.Should().ContainSingle();
        _unitOfWork.Verify(x => x.CommitAsync(), Times.Never);
        _events.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveUserSchemes_Reset_NoNames_DoesNotReadTheStore()
    {
        StoreRow("OTP", isActive: true);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [], [null, ""]);

        _repositoryCount.Should().Be(0);
        _events.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveUserSchemes_StoresAndResetsInOneCommit_AndPublishesOnce()
    {
        StoreRow("Password", isActive: false);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "OTP", IsActive = false }], ["Password"]);

        _rows.Select(x => (x.Name, x.IsActive)).Should().Equal(("OTP", false));
        _unitOfWork.Verify(x => x.CommitAsync(), Times.Once);
        _events.Should().ContainSingle().Which.Schemes.Select(x => x.Name).Should().Equal("OTP");
    }

    [Fact]
    public async Task SaveUserSchemes_AMethodBothStoredAndReset_IsStored()
    {
        StoreRow("Password", isActive: true);
        var service = CreateService();

        await service.SaveUserSchemesAsync(_userId, [new UserAuthenticationScheme { Name = "Password", IsActive = false }], ["password"]);

        _rows.Should().ContainSingle().Which.IsActive.Should().BeFalse();
    }

    #endregion

    private UserAuthenticationSchemeEntity StoreRow(string name, bool isActive, string userId = null)
    {
        var row = new UserAuthenticationSchemeEntity
        {
            Id = Guid.NewGuid().ToString(),
            UserId = userId ?? _userId,
            Name = name,
            IsActive = isActive,
        };
        _rows.Add(row);

        return row;
    }

    private UserAuthenticationService CreateService()
    {
        var cache = new PlatformMemoryCache(
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(new CachingOptions { CacheEnabled = true, CacheSlidingExpiration = TimeSpan.FromMinutes(15) }),
            new Mock<ILogger<PlatformMemoryCache>>().Object);

        return new UserAuthenticationService(CreateRepository, cache, _eventPublisher.Object);
    }

    private ISecurityRepository CreateRepository()
    {
        _repositoryCount++;

        var repository = new Mock<ISecurityRepository>();
        repository.Setup(x => x.UserAuthenticationSchemes).Returns(() => new List<UserAuthenticationSchemeEntity>(_rows).BuildMock());
        repository.Setup(x => x.UnitOfWork).Returns(_unitOfWork.Object);
        repository.Setup(x => x.Add(It.IsAny<UserAuthenticationSchemeEntity>())).Callback<UserAuthenticationSchemeEntity>(_rows.Add);
        repository.Setup(x => x.Remove(It.IsAny<UserAuthenticationSchemeEntity>())).Callback<UserAuthenticationSchemeEntity>(x => _rows.Remove(x));

        return repository.Object;
    }
}
