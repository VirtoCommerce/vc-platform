using System;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Core.Security.SignInMethods;

/// <summary>
/// Whether a sign-in method (Password, an SSO provider, Passkey, OTP...) is enabled for one user. A method without a
/// stored scheme is enabled, the way a store without a stored authentication scheme allows it.
/// </summary>
public class UserAuthenticationScheme : AuditableEntity, ICloneable
{
    public string UserId { get; set; }

    /// <summary>
    /// The sign-in method name, as <see cref="SignInMethod.Name"/> gives it.
    /// </summary>
    public string Name { get; set; }

    public bool IsActive { get; set; }

    public virtual object Clone()
    {
        return MemberwiseClone();
    }
}
