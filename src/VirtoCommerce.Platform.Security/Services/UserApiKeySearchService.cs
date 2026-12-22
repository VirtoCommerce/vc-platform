using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Security.Repositories;

namespace VirtoCommerce.Platform.Security.Services
{
    public class UserApiKeySearchService : IUserApiKeySearchService
    {
        private readonly IScopedFactory<ISecurityRepository> _repositoryFactory;

        [Obsolete("Use the constructor that takes IScopedFactory<T> instead.", DiagnosticId = "VC0016", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
        protected UserApiKeySearchService(Func<ISecurityRepository> repositoryFactory)
            : this(new DelegateScopedFactory<ISecurityRepository>(repositoryFactory))
        {
        }

        public UserApiKeySearchService(IScopedFactory<ISecurityRepository> repositoryFactory)
        {
            _repositoryFactory = repositoryFactory;
        }

        public async Task<UserApiKeySearchResult> SearchAsync(UserApiKeySearchCriteria criteria, bool clone = true)
        {
            using (var scopedRepository = _repositoryFactory.Create())
            {
                var repository = scopedRepository.Service;
                if (criteria == null)
                {
                    throw new ArgumentNullException(nameof(criteria));
                }

                var result = AbstractTypeFactory<UserApiKeySearchResult>.TryCreateInstance();

                var query = repository.UserApiKeys.AsNoTracking();
                result.TotalCount = await query.CountAsync();

                var sortInfos = criteria.SortInfos;
                if (sortInfos.IsNullOrEmpty())
                {
                    // By Id: hashed keys have no ApiKey, and paging (backup export) over an all-null column
                    // has no stable order.
                    sortInfos = new[] { new SortInfo { SortColumn = ReflectionUtility.GetPropertyName<UserApiKey>(x => x.Id), SortDirection = SortDirection.Ascending } };
                }
                var apiKeysEntities = await query.OrderBySortInfos(sortInfos).Skip(criteria.Skip).Take(criteria.Take).ToArrayAsync();
                result.Results = apiKeysEntities.Select(x => x.ToModel(AbstractTypeFactory<UserApiKey>.TryCreateInstance())).ToArray();

                return result;
            }
        }
    }
}
