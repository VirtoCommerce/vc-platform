using VirtoCommerce.Platform.Core.Events;

namespace VirtoCommerce.Platform.Core.Security.Events;

/// <summary>
/// A sign-in key of a user (a password, an external login, a passkey...) was removed by another user.
/// </summary>
public class UserSignInKeyRemovedEvent(string userId, string signInMethodName, string keyId, string removedBy) : DomainEvent
{
    public string UserId { get; set; } = userId;

    public string SignInMethodName { get; set; } = signInMethodName;

    public string KeyId { get; set; } = keyId;

    /// <summary>
    /// The user name of the user who removed the key.
    /// </summary>
    public string RemovedBy { get; set; } = removedBy;
}
