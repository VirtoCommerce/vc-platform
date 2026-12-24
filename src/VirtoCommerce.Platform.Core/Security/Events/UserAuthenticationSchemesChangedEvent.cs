using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Security.SignInMethods;

namespace VirtoCommerce.Platform.Core.Security.Events;

/// <summary>
/// The sign-in methods enabled for a user have changed.
/// </summary>
public class UserAuthenticationSchemesChangedEvent(string userId, IList<UserAuthenticationScheme> schemes) : DomainEvent
{
    public string UserId { get; set; } = userId;

    /// <summary>
    /// The schemes as stored after the change.
    /// </summary>
    public IList<UserAuthenticationScheme> Schemes { get; set; } = schemes;
}
