using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Search;

namespace VirtoCommerce.Platform.Security.Services
{
    public class UserSearchService : IUserSearchService
    {
        private readonly IScopedFactory<UserManager<ApplicationUser>> _userManagerFactory;
        private readonly IScopedFactory<RoleManager<Role>> _roleManagerFactory;

        [Obsolete("Use the constructor that takes IScopedFactory<T> instead.", DiagnosticId = "VC0016", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
        protected UserSearchService(Func<UserManager<ApplicationUser>> userManager, Func<RoleManager<Role>> roleManagerFactory)
            : this(new DelegateScopedFactory<UserManager<ApplicationUser>>(userManager), new DelegateScopedFactory<RoleManager<Role>>(roleManagerFactory))
        {
        }

        public UserSearchService(IScopedFactory<UserManager<ApplicationUser>> userManager, IScopedFactory<RoleManager<Role>> roleManagerFactory)
        {
            _userManagerFactory = userManager;
            _roleManagerFactory = roleManagerFactory;
        }

        public async Task<UserSearchResult> SearchUsersAsync(UserSearchCriteria criteria)
        {
            using var scopedUserManager = _userManagerFactory.Create();
            var userManager = scopedUserManager.Service;
            using var scopedRoleManager = _roleManagerFactory.Create();
            var roleManager = scopedRoleManager.Service;

            if (criteria == null)
            {
                throw new ArgumentNullException(nameof(criteria));
            }
            if (!userManager.SupportsQueryableUsers)
            {
                throw new NotSupportedException();
            }

            var result = AbstractTypeFactory<UserSearchResult>.TryCreateInstance();
            var query = userManager.Users.Include(x => x.UserRoles) as IQueryable<ApplicationUser>;

            if (!criteria.ObjectIds.IsNullOrEmpty())
            {
                query = query.Where(x => criteria.ObjectIds.Contains(x.Id));
            }

            if (criteria.Keyword != null)
            {
                query = query.Where(x => x.UserName.Contains(criteria.Keyword));
            }

            if (!string.IsNullOrEmpty(criteria.MemberId))
            {
                query = query.Where(x => x.MemberId == criteria.MemberId);
            }

            if (!criteria.MemberIds.IsNullOrEmpty())
            {
                query = query.Where(x => criteria.MemberIds.Contains(x.MemberId));
            }

            if (criteria.ModifiedSinceDate != null && criteria.ModifiedSinceDate != default(DateTime))
            {
                query = query.Where(x => x.ModifiedDate > criteria.ModifiedSinceDate);
            }

            if (!criteria.Roles.IsNullOrEmpty())
            {
                if (!roleManager.SupportsQueryableRoles)
                {
                    throw new NotSupportedException();
                }
                var normalizedRoleNames = criteria.Roles.Select(roleManager.NormalizeKey).ToArray();
                var rolesIds = await roleManager.Roles.Where(x => normalizedRoleNames.Contains(x.NormalizedName)).Select(x => x.Id).Distinct().ToArrayAsync();

                query = query.Where(x => x.UserRoles.Any(r => rolesIds.Contains(r.RoleId)));
            }

#pragma warning disable VC0014 // Obsolete LasLoginDate kept for backward compatibility
            if (criteria.LasLoginDate != null && criteria.LasLoginDate != default(DateTime))
            {
                query = query.Where(x => x.LastLoginDate != null && x.LastLoginDate <= criteria.LasLoginDate);
            }
#pragma warning restore VC0014

            if (criteria.OnlyUnlocked)
            {
                query = query.Where(x => x.LockoutEnabled && (x.LockoutEnd == null || x.LockoutEnd <= DateTime.UtcNow));
            }

            if (criteria.OnlyLocked)
            {
                query = query.Where(x => x.LockoutEnabled && x.LockoutEnd != null && x.LockoutEnd > DateTime.UtcNow);
            }

            if (criteria.EmailConfirmed.HasValue)
            {
                query = query.Where(x => x.EmailConfirmed == criteria.EmailConfirmed.Value);
            }

            if (!string.IsNullOrEmpty(criteria.UserType))
            {
                query = query.Where(x => x.UserType == criteria.UserType);
            }

            if (!string.IsNullOrEmpty(criteria.Status))
            {
                query = query.Where(x => x.Status == criteria.Status);
            }

            if (!string.IsNullOrEmpty(criteria.StoreId))
            {
                query = query.Where(x => x.StoreId == criteria.StoreId);
            }

            if (criteria.LoginStartDate != null && criteria.LoginStartDate != default(DateTime))
            {
                query = query.Where(x => x.LastLoginDate != null && x.LastLoginDate >= criteria.LoginStartDate);
            }

            if (criteria.LoginEndDate != null && criteria.LoginEndDate != default(DateTime))
            {
                query = query.Where(x => x.LastLoginDate != null && x.LastLoginDate <= criteria.LoginEndDate);
            }

            result.TotalCount = await query.CountAsync();

            var sortInfos = criteria.SortInfos;
            if (sortInfos.IsNullOrEmpty())
            {
                sortInfos = new[] { new SortInfo { SortColumn = ReflectionUtility.GetPropertyName<ApplicationUser>(x => x.UserName), SortDirection = SortDirection.Descending } };
            }

            result.Results = await query
                .OrderBySortInfos(sortInfos)
                .Skip(criteria.Skip)
                .Take(criteria.Take)
                .AsSplitQuery()
                .ToArrayAsync();

            foreach (var user in result.Results)
            {
                user.Roles = await roleManager.Roles.Where(x => user.UserRoles.Select(y => y.RoleId).Contains(x.Id)).ToListAsync();
            }

            return result;
        }
    }
}
