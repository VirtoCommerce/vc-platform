using System;

namespace VirtoCommerce.Platform.Core.Security
{
    public class PasswordOptionsExtended
    {
        /// <summary>
        /// The number of recent user's passwords to check during the password validation. Old password can't be reused for this number of cycles. Value of "0" or not defined - password history disabled.
        /// </summary>
        public int? PasswordHistory { get; set; }

        /// <summary>
        /// The time limit after which a user can request a password reset.
        /// </summary>
        public TimeSpan RepeatedResetPasswordTimeLimit { get; set; } = TimeSpan.FromMinutes(1);

        /// <summary>
        /// Enable or disable manually setting passwords for users in the system.
        /// </summary>
        public bool PasswordChangeByAdminEnabled { get; set; } = true;

        /// <summary>
        /// The public address of the platform that password reset links are built from, for example "https://admin.example.com".
        /// When empty, links are built from the address of the request.
        /// </summary>
        public string ResetPasswordBaseUrl { get; set; }
    }
}
