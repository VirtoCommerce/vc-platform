using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Domain;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.GenericCrud;
using VirtoCommerce.Platform.Data.GenericCrud;
using Xunit;

namespace VirtoCommerce.Platform.Tests.GenericCrud;

/// <summary>
/// Search services ignore Crud:MaxResultWindow unless Crud:EnforceResultWindowInServices is on.
/// </summary>
public class SearchServiceResultWindowTests
{
    private const int MaxResultWindow = 10000;

    [Fact]
    public async Task SearchAsync_TakeMaxValue_ReturnsEverything()
    {
        var service = CreateService(count: 3);

        var result = await service.SearchAsync(new WindowCriteria { Take = int.MaxValue });

        result.TotalCount.Should().Be(3);
        result.Results.Select(x => x.Id).Should().Equal("000000", "000001", "000002");
    }

    [Fact]
    public async Task SearchAsync_SkipPastTheWindow_ReturnsThePage()
    {
        var service = CreateService(count: MaxResultWindow + 30);

        var result = await service.SearchAsync(new WindowCriteria { Skip = MaxResultWindow, Take = 20 });

        result.Results.Select(x => x.Id).Should().Equal(Enumerable.Range(MaxResultWindow, 20).Select(ToId));
    }

    [Fact]
    public async Task SearchAllAsync_SetLargerThanTheWindow_ReturnsEverything()
    {
        var service = CreateService(count: MaxResultWindow + 1);

        var all = await service.SearchAllAsync(new WindowCriteria { Take = 1000 });

        all.Should().HaveCount(MaxResultWindow + 1);
        all.Select(x => x.Id).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task EnforcedInServices_TakeMaxValue_Throws()
    {
        var service = CreateService(count: 3, enforceInServices: true);

        var act = () => service.SearchAsync(new WindowCriteria { Take = int.MaxValue });

        (await act.Should().ThrowAsync<PlatformException>())
            .WithMessage($"Results window {int.MaxValue} exceeds maximum allowed value {MaxResultWindow}");
    }

    [Fact]
    public async Task EnforcedInServices_SkipPlusTakeOverflowsInt_Throws()
    {
        var service = CreateService(count: 3, enforceInServices: true);

        var act = () => service.SearchAsync(new WindowCriteria { Skip = 1, Take = int.MaxValue });

        (await act.Should().ThrowAsync<PlatformException>())
            .WithMessage($"Results window 2147483648 exceeds maximum allowed value {MaxResultWindow}");
    }

    [Fact]
    public async Task EnforcedInServices_SearchAllPastTheWindow_Throws()
    {
        var service = CreateService(count: MaxResultWindow + 1, enforceInServices: true);

        var act = () => service.SearchAllAsync(new WindowCriteria { Take = 1000 });

        await act.Should().ThrowAsync<PlatformException>();
    }

    [Fact]
    public async Task EnforcedInServices_WithinTheWindow_ReturnsThePage()
    {
        var service = CreateService(count: 30, enforceInServices: true);

        var result = await service.SearchAsync(new WindowCriteria { Skip = 10, Take = 20 });

        result.Results.Should().HaveCount(20);
    }

    [Fact]
    public async Task EnforcedInServices_DefaultWindow_MeansNoLimit()
    {
        var service = CreateService(count: 3, enforceInServices: true, maxResultWindow: int.MaxValue);

        var result = await service.SearchAsync(new WindowCriteria { Skip = 1, Take = int.MaxValue });

        result.Results.Should().HaveCount(2);
    }

    [Fact]
    public void EnforceResultWindowInServices_IsOffByDefault()
    {
        new CrudOptions().EnforceResultWindowInServices.Should().BeFalse();
    }

    [Fact]
    public void SearchCriteria_DefaultTake_Is100()
    {
        new WindowCriteria().Take.Should().Be(100);
    }

    [Theory]
    [InlineData(0, 20, true)]
    [InlineData(0, MaxResultWindow, true)]
    [InlineData(MaxResultWindow, 0, true)]
    [InlineData(0, MaxResultWindow + 1, false)]
    [InlineData(0, int.MaxValue, false)]
    [InlineData(1, int.MaxValue, false)]
    [InlineData(int.MaxValue, int.MaxValue, false)]
    public void IsWithinResultWindow_ComputesTheSumWithoutOverflow(int skip, int take, bool expected)
    {
        new CrudOptions { MaxResultWindow = MaxResultWindow }.IsWithinResultWindow(skip, take).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, int.MaxValue)]
    [InlineData(1, int.MaxValue)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void IsWithinResultWindow_DefaultWindow_MeansNoLimit(int skip, int take)
    {
        new CrudOptions().IsWithinResultWindow(skip, take).Should().BeTrue();
    }

    private static string ToId(int index) => index.ToString("D6");

    private static WindowSearchService CreateService(int count, bool enforceInServices = false, int maxResultWindow = MaxResultWindow)
    {
        var ids = Enumerable.Range(0, count).Select(ToId).ToList();

        var crudService = new Mock<ICrudService<WindowModel>>();
        crudService
            .Setup(x => x.GetAsync(It.IsAny<IList<string>>(), It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync((IList<string> modelIds, string _, bool _) => [.. modelIds.Select(id => new WindowModel { Id = id })]);

        var crudOptions = new CrudOptions { MaxResultWindow = maxResultWindow, EnforceResultWindowInServices = enforceInServices };

        return new WindowSearchService(ids, crudService.Object, crudOptions);
    }

    public sealed class WindowModel : Entity, ICloneable
    {
        public object Clone() => MemberwiseClone();
    }

    public sealed class WindowEntity : Entity, IDataEntity<WindowEntity, WindowModel>
    {
        public WindowModel ToModel(WindowModel model)
        {
            model.Id = Id;
            return model;
        }

        public WindowEntity FromModel(WindowModel model, PrimaryKeyResolvingMap pkMap)
        {
            Id = model.Id;
            return this;
        }

        public void Patch(WindowEntity target)
        {
            // Not used by the search
        }
    }

    public sealed class WindowCriteria : SearchCriteriaBase;

    public sealed class WindowSearchResult : GenericSearchResult<WindowModel>;

    /// <summary>
    /// Reads ids from memory instead of a database.
    /// </summary>
#pragma warning disable VC0016 // Type or member is obsolete
    private sealed class WindowSearchService(List<string> ids, ICrudService<WindowModel> crudService, CrudOptions crudOptions)
        : SearchService<WindowCriteria, WindowSearchResult, WindowModel, WindowEntity>(
            () => null,
            new PlatformMemoryCache(new MemoryCache(new MemoryCacheOptions()), Options.Create(new CachingOptions()), NullLogger<PlatformMemoryCache>.Instance),
            crudService,
            Options.Create(crudOptions))
#pragma warning restore VC0016 // Type or member is obsolete
    {

        protected override IQueryable<WindowEntity> BuildQuery(IRepository repository, WindowCriteria criteria)
        {
            throw new NotSupportedException();
        }

        protected override Task<GenericSearchResult<string>> SearchIdsNoCacheAsync(WindowCriteria criteria)
        {
            return Task.FromResult(new GenericSearchResult<string>
            {
                TotalCount = ids.Count,
                Results = [.. ids.Skip(criteria.Skip).Take(criteria.Take)],
            });
        }
    }
}
