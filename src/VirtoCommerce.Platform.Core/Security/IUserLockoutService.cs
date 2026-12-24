using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;

namespace VirtoCommerce.Platform.Core.Security;

public interface IUserLockoutService
{
    Task<IdentityResult> LockAsync(ApplicationUser user);

    Task<IdentityResult> UnlockAsync(ApplicationUser user);
}
