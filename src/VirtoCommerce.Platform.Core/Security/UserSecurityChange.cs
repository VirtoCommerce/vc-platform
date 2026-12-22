using System.Collections.Generic;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// What a create or an update of a user changes in its roles, account type and administrator flag.
/// </summary>
public class UserSecurityChange
{
    /// <summary>
    /// True when the change creates the user: there is no stored state.
    /// </summary>
    public bool IsUserCreation { get; set; }

    public bool StoredIsAdministrator { get; set; }

    public bool NewIsAdministrator { get; set; }

    public string StoredAccountType { get; set; }

    public string NewAccountType { get; set; }

    /// <summary>
    /// The account type a new user may get without platform:security:update:accounttype or platform:security:update:role:
    /// the DefaultAccountType setting.
    /// </summary>
    public string DefaultAccountType { get; set; }

    /// <summary>
    /// The roles the change adds to the user, with their permissions as stored.
    /// </summary>
    public IList<Role> AddedRoles { get; set; } = [];

    /// <summary>
    /// The roles the change removes from the user, with their permissions as stored.
    /// </summary>
    public IList<Role> RemovedRoles { get; set; } = [];

    /// <summary>
    /// The roles the user has and keeps, with their permissions as stored. When the account type changes, they must be
    /// allowed for the new account type too.
    /// </summary>
    public IList<Role> KeptRoles { get; set; } = [];
}
