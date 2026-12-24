namespace VirtoCommerce.Platform.Core.Settings
{
    /// <summary>
    /// Options of the configuration section VirtoCommerce:SecureSettings.
    /// </summary>
    public class SecureSettingsOptions
    {
        public const string SectionName = "VirtoCommerce:SecureSettings";

        /// <summary>
        /// Show a fingerprint of each secret setting value in API responses. On by default.
        /// </summary>
        public bool FingerprintEnabled { get; set; } = true;

        /// <summary>
        /// The key of the fingerprint. When empty, the platform generates a key once and keeps it in a hidden setting.
        /// Set the same key on several installations to compare their fingerprints.
        /// </summary>
        public string FingerprintKey { get; set; }
    }
}
