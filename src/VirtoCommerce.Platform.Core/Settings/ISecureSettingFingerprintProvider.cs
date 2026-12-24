namespace VirtoCommerce.Platform.Core.Settings
{
    /// <summary>
    /// Computes the fingerprint that API responses show for a <see cref="SettingValueType.SecureString"/> setting value.
    /// </summary>
    public interface ISecureSettingFingerprintProvider
    {
        /// <summary>
        /// Returns a short keyed fingerprint of the value, or null when fingerprints are turned off.
        /// </summary>
        string GetFingerprint(string value);
    }
}
