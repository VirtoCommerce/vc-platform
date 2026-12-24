namespace VirtoCommerce.Platform.Web.Model.Security;

public class UserSignInMethodState
{
    public string Name { get; set; }

    /// <summary>
    /// Enable or disable the method for the account; null removes the setting of the account, so that the method
    /// follows the defaults of the account type again.
    /// </summary>
    public bool? IsActive { get; set; }
}
