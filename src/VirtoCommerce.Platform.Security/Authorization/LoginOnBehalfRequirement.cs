using static VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Security.Authorization;

public class LoginOnBehalfRequirement() : PermissionAuthorizationRequirement(SecurityLoginOnBehalf);
