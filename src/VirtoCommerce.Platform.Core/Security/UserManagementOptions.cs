using System.Collections.Generic;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// What the current user may do with a user's account and roles, for user editors: the platform checks the same on save.
/// </summary>
public class UserManagementOptions
{
    /// <summary>
    /// Whether the current user may manage the account. True for a new user and for the own account.
    /// </summary>
    public bool CanManage { get; set; }

    /// <summary>
    /// Why the current user may not manage the account; empty when it may.
    /// </summary>
    public IList<string> ManagementDenialReasons { get; set; } = [];

    /// <summary>
    /// The names of the roles the current user may assign to the account or remove from it, for the requested account type;
    /// empty when the roles were not asked for.
    /// </summary>
    public IList<string> AssignableRoleNames { get; set; } = [];
}
