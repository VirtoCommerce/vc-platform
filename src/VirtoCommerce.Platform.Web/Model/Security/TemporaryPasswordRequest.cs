namespace VirtoCommerce.Platform.Web.Model.Security;

/// <summary>
/// A temporary password: the user must always change it at the next sign-in.
/// </summary>
public class TemporaryPasswordRequest
{
    public string NewPassword { get; set; }
}
