namespace VirtoCommerce.Platform.Web.Model.Security
{
    /// <summary>
    /// Whether an account can be locked out, after too many failed sign-in attempts or by an administrator.
    /// </summary>
    public class UserLockoutRequest
    {
        /// <summary>
        /// True: the account can be locked out. False: it cannot, and a lock it has is not applied.
        /// </summary>
        public bool Enabled { get; set; }
    }
}
