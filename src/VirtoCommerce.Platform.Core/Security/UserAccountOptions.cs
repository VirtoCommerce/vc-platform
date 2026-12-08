using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// The account types and statuses users may have, for user editors.
/// </summary>
public class UserAccountOptions
{
    /// <summary>
    /// The account types: Key is the value stored in a user, Value is its name in the requested language.
    /// </summary>
    public IList<KeyValue> AccountTypes { get; set; } = [];

    public string DefaultAccountType { get; set; }

    /// <summary>
    /// The account types the current user may create users of.
    /// </summary>
    public IList<string> CreatableAccountTypes { get; set; } = [];

    /// <summary>
    /// The account statuses: Key is the value stored in a user, Value is its name in the requested language.
    /// </summary>
    public IList<KeyValue> AccountStatuses { get; set; } = [];

    public string DefaultAccountStatus { get; set; }
}
