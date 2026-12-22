using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MockQueryable.Moq;
using Moq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Domain;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.GenericCrud;
using VirtoCommerce.Platform.Data.Extensions;
using VirtoCommerce.Platform.Data.GenericCrud;
using VirtoCommerce.Platform.Tests.Common;
using VirtoCommerce.Platform.Tests.UnitTests;
using Xunit;

namespace VirtoCommerce.Platform.Tests.GenericCrud;

// Each operation of the generic bases creates its repository through the factory and releases it when the operation ends:
// the repository's DI scope with IScopedFactory<T>, the repository itself with a legacy Func<T>.
[Trait("Category", "Unit")]
public class RepositoryScopeTests
{
    private readonly Mock<ITestRepository> _repository = new();
    private readonly Mock<IServiceScope> _scope = new();
    private int _scopesCreated;

    public RepositoryScopeTests()
    {
        _repository.Setup(x => x.UnitOfWork).Returns(Mock.Of<IUnitOfWork>());
        _repository.Setup(x => x.Entities).Returns(new List<TestEntity> { new() { Id = "1", OuterId = "a", Name = "A" } }.BuildMockDbSet().Object);
    }

    [Fact]
    public async Task GetAsync_ScopedFactory_DisposesTheRepositoryScope()
    {
        // Arrange
        var service = new ScopedCrudService(CreateScopedFactory());

        // Act
        var models = await service.GetAsync(["1"]);

        // Assert
        models.Should().ContainSingle();
        _scopesCreated.Should().Be(1);
        _scope.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task SaveChangesAsync_ScopedFactory_DisposesTheRepositoryScope()
    {
        // Arrange
        var service = new ScopedCrudService(CreateScopedFactory());

        // Act
        await service.SaveChangesAsync([new TestModel { Id = "1", Name = "B" }]);

        // Assert
        _scopesCreated.Should().Be(1);
        _scope.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_ScopedFactory_DisposesEveryRepositoryScope()
    {
        // Arrange
        var service = new ScopedCrudService(CreateScopedFactory());

        // Act
        await service.DeleteAsync(["1"]);

        // Assert
        _scopesCreated.Should().Be(2, "one scope loads the models, another deletes them");
        _scope.Verify(x => x.Dispose(), Times.Exactly(2));
    }

    [Fact]
    public async Task SearchAsync_ScopedFactory_DisposesTheRepositoryScope()
    {
        // Arrange
        var service = new ScopedSearchService(CreateScopedFactory(), CreateCrudService());

        // Act
        var result = await service.SearchAsync(new TestSearchCriteria { Sort = nameof(TestEntity.Name), Take = 10 });

        // Assert
        result.Results.Should().ContainSingle();
        _scopesCreated.Should().Be(1);
        _scope.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task GetByOuterIdsAsync_ScopedFactory_DisposesEveryRepositoryScope()
    {
        // Arrange
        var service = new ScopedOuterEntityService(CreateScopedFactory());

        // Act
        var models = await service.GetByOuterIdsAsync(["a"]);

        // Assert
        models.Should().ContainSingle();
        _scopesCreated.Should().Be(2, "one scope finds the ids by outer id, another loads the models");
        _scope.Verify(x => x.Dispose(), Times.Exactly(2));
    }

    [Fact]
    public async Task EveryOperation_FactoryFromPlatformServices_DisposesTheWholeScope()
    {
        // Arrange
        var asyncOnlyServices = new List<ScopedServiceTests.AsyncOnlyService>();
        var services = new ServiceCollection();
        services.AddPlatformServices(new ConfigurationBuilder().Build());
        services.AddScoped<ScopedServiceTests.AsyncOnlyService>();
        services.AddTransient<ITestRepository>(sp =>
        {
            asyncOnlyServices.Add(sp.GetRequiredService<ScopedServiceTests.AsyncOnlyService>());
            return _repository.Object;
        });
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IScopedFactory<ITestRepository>>();
        var crudService = new ScopedCrudService(factory);
        var searchService = new ScopedSearchService(factory, CreateCrudService());
        var outerEntityService = new ScopedOuterEntityService(factory);

        // Act
        await crudService.GetAsync(["1"]);
        await crudService.SaveChangesAsync([new TestModel { Id = "1", OuterId = "a", Name = "B" }]);
        await crudService.DeleteAsync(["1"]);
        await searchService.SearchAsync(new TestSearchCriteria { Sort = nameof(TestEntity.Name), Take = 10 });
        await outerEntityService.GetByOuterIdsAsync(["a"]);

        // Assert
        asyncOnlyServices.Should().HaveCountGreaterThanOrEqualTo(5)
            .And.OnlyContain(x => x.IsDisposed, "a scope that holds a service implementing only IAsyncDisposable must be disposed asynchronously");
        _repository.Verify(x => x.Dispose(), Times.Exactly(asyncOnlyServices.Count), "each scope disposes the repository it created");
    }

    [Fact]
    public async Task GetAsync_LegacyFuncConstructor_DisposesTheRepository()
    {
        // Arrange
        var service = new CrudServiceMock(() => _repository.Object, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>());

        // Act
        var models = await service.GetAsync(["1"]);

        // Assert
        models.Should().ContainSingle();
        _repository.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task SearchAsync_LegacyFuncConstructor_DisposesTheRepository()
    {
        // Arrange
        var service = new LegacySearchService(() => _repository.Object, CreateCrudService());

        // Act
        var result = await service.SearchAsync(new TestSearchCriteria { Sort = nameof(TestEntity.Name), Take = 10 });

        // Assert
        result.Results.Should().ContainSingle();
        _repository.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task GetByOuterIdsAsync_LegacyFuncConstructor_DisposesTheRepository()
    {
        // Arrange
        var service = new TestOuterEntityService(() => _repository.Object, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>());

        // Act
        var models = await service.GetByOuterIdsAsync(["a"]);

        // Assert
        models.Should().ContainSingle();
        _repository.Verify(x => x.Dispose(), Times.Exactly(2));
    }

    [Fact]
    public void LegacyFuncConstructor_NullFactory_ConstructsAsBefore()
    {
        // Act
        var construct = () =>
        {
            _ = new CrudServiceMock(null, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>());
            _ = new LegacySearchService(null, CreateCrudService());
            _ = new TestOuterEntityService(null, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>());
        };

        // Assert
        construct.Should().NotThrow("a null Func<T> used to fail only when the repository was requested");
    }

    private IScopedFactory<ITestRepository> CreateScopedFactory()
    {
        return new DelegateScopedFactory<ITestRepository>(() =>
        {
            _scopesCreated++;
            return new ScopedService<ITestRepository>(_repository.Object, _scope.Object);
        });
    }

    private static ICrudService<TestModel> CreateCrudService()
    {
        var crudService = new Mock<ICrudService<TestModel>>();
        crudService
            .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> ids, string _, bool _) => ids.Select(x => new TestModel { Id = x }).ToList());

        return crudService.Object;
    }

    private static IList<TestEntity> LoadEntities(IRepository repository, IList<string> ids)
    {
        return ((ITestRepository)repository).Entities.Where(x => ids.Contains(x.Id)).ToList();
    }

    private sealed class TestSearchCriteria : SearchCriteriaBase;

    private sealed class ScopedCrudService(IScopedFactory<ITestRepository> repositoryFactory)
        : CrudService<TestModel, TestEntity, TestChangeEvent, TestChangedEvent>(repositoryFactory, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>())
    {
        protected override Task<IList<TestEntity>> LoadEntities(IRepository repository, IList<string> ids, string responseGroup)
        {
            return Task.FromResult(RepositoryScopeTests.LoadEntities(repository, ids));
        }
    }

    private sealed class ScopedSearchService(IScopedFactory<ITestRepository> repositoryFactory, ICrudService<TestModel> crudService)
        : SearchService<TestSearchCriteria, GenericSearchResult<TestModel>, TestModel, TestEntity>(
            repositoryFactory, MemoryCacheMockHelper.GetPlatformMemoryCache(), crudService, Options.Create(new CrudOptions()))
    {
        protected override IQueryable<TestEntity> BuildQuery(IRepository repository, TestSearchCriteria criteria)
        {
            return ((ITestRepository)repository).Entities;
        }
    }

    private sealed class ScopedOuterEntityService(IScopedFactory<ITestRepository> repositoryFactory)
        : OuterEntityService<TestModel, TestEntity, TestChangeEvent, TestChangedEvent>(repositoryFactory, MemoryCacheMockHelper.GetPlatformMemoryCache(), Mock.Of<IEventPublisher>())
    {
        protected override Task<IList<TestEntity>> LoadEntities(IRepository repository, IList<string> ids, string responseGroup)
        {
            return Task.FromResult(RepositoryScopeTests.LoadEntities(repository, ids));
        }

        protected override IQueryable<TestEntity> GetEntitiesQuery(IRepository repository)
        {
            return ((ITestRepository)repository).Entities;
        }
    }

#pragma warning disable VC0016 // Type or member is obsolete
    private sealed class LegacySearchService(Func<IRepository> repositoryFactory, ICrudService<TestModel> crudService)
        : SearchService<TestSearchCriteria, GenericSearchResult<TestModel>, TestModel, TestEntity>(
            repositoryFactory, MemoryCacheMockHelper.GetPlatformMemoryCache(), crudService, Options.Create(new CrudOptions()))
#pragma warning restore VC0016 // Type or member is obsolete
    {
        protected override IQueryable<TestEntity> BuildQuery(IRepository repository, TestSearchCriteria criteria)
        {
            return ((ITestRepository)repository).Entities;
        }
    }
}
