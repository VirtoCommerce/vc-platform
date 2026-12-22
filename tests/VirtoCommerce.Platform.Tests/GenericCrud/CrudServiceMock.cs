using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Data.GenericCrud;

namespace VirtoCommerce.Platform.Tests.GenericCrud
{
    public class CrudServiceMock : CrudService<TestModel, TestEntity, TestChangeEvent, TestChangedEvent>
    {
#pragma warning disable VC0016 // Type or member is obsolete
        public CrudServiceMock(Func<IRepository> repositoryFactory, IPlatformMemoryCache platformMemoryCache, IEventPublisher eventPublisher)
            : base(repositoryFactory, platformMemoryCache, eventPublisher)
        {
        }
#pragma warning restore VC0016 // Type or member is obsolete

        public int BeforeAndAfterSaveChangesCalled { get; set; }
        public bool SoftDeleteCalled { get; set; }
        public bool AfterDeleteAsyncCalled { get; set; }

        protected override Task<IList<TestEntity>> LoadEntities(IRepository repository, IList<string> ids, string responseGroup)
        {
            IList<TestEntity> entities = ids
                .Select(x => AbstractTypeFactory<TestEntity>.TryCreateInstance().FromModel(new TestModel { Id = x }, new PrimaryKeyResolvingMap()))
                .ToList();

            // Only the data source sets the concurrency token, FromModel leaves it null.
            foreach (var entity in entities)
            {
                entity.RowVersion = [1, 2, 3];
            }

            return Task.FromResult(entities);
        }

        protected override TestModel ProcessModel(string responseGroup, TestEntity entity, TestModel model)
        {
            model.Name = "ProcessModelCalled";
            return model;
        }

        protected override Task BeforeSaveChanges(IList<TestModel> models)
        {
            BeforeAndAfterSaveChangesCalled++;
            return Task.CompletedTask;
        }

        protected override Task AfterSaveChangesAsync(IList<TestModel> models, IList<GenericChangedEntry<TestModel>> changedEntries)
        {
            BeforeAndAfterSaveChangesCalled++;
            return Task.CompletedTask;
        }

        protected override Task SoftDelete(IRepository repository, IList<string> ids)
        {
            SoftDeleteCalled = true;
            return Task.CompletedTask;
        }

        protected override Task AfterDeleteAsync(IList<TestModel> models, IList<GenericChangedEntry<TestModel>> changedEntries)
        {
            AfterDeleteAsyncCalled = true;
            return Task.CompletedTask;
        }
    }
}
