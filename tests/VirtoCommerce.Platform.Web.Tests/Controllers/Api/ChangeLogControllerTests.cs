using System.Linq;
using Microsoft.AspNetCore.Authorization;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Web.Controllers.Api;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Controllers.Api
{
    [Trait("Category", "Unit")]
    public class ChangeLogControllerTests
    {
        [Theory]
        [InlineData(nameof(ChangeLogController.SearchChanges))]
        [InlineData(nameof(ChangeLogController.SearchChangesV2))]
        [InlineData(nameof(ChangeLogController.SearchTypeChangeHistory))]
        public void SearchAction_RequiresChangeLogReadPermission(string actionName)
        {
            var method = typeof(ChangeLogController).GetMethod(actionName);

            Assert.Empty(method!.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true));
            var policies = method.GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true).Cast<AuthorizeAttribute>().Select(x => x.Policy);
            Assert.Contains(PlatformConstants.Security.Permissions.ChangeLogRead, policies);
            Assert.Contains(PlatformConstants.Security.Permissions.ChangeLogRead, PlatformConstants.Security.Permissions.AllPermissions);
        }
    }
}
