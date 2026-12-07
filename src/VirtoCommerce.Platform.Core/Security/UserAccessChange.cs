using System.Collections.Generic;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// What a create or an update of a user changes in the user's access: roles, account type and the administrator flag.
/// </summary>
public class UserAccessChange
{
    /// <summary>
    /// True when the change creates the user: there is no stored state.
    /// </summary>
    public bool IsUserCreation { get; set; }

    public bool StoredIsAdministrator { get; set; }

    public bool NewIsAdministrator { get; set; }

    /// <summary>
    /// Stored account type. Ignored when <see cref="IsUserCreation"/> is true.
    /// </summary>
    public string StoredUserType { get; set; }

    public string NewUserType { get; set; }

    /// <summary>
    /// Names of the roles the change adds to the user.
    /// </summary>
    public IList<string> AddedRoles { get; set; } = [];

    /// <summary>
    /// Names of the roles the change removes from the user.
    /// </summary>
    public IList<string> RemovedRoles { get; set; } = [];
}
