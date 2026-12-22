namespace VirtoCommerce.Platform.Core.Security;

/// <summary>
/// Limits a permission to users of one account type. <see cref="PermissionScope.Scope"/> holds a
/// <see cref="UserType"/> name: Customer, Manager or Administrator.
/// </summary>
public sealed class AccountTypeScope : PermissionScope;
