using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Data.Settings
{
    /// <summary>
    /// Fingerprint = the first 4 bytes of HMAC-SHA256(key, value), as 8 lowercase hex characters.
    /// The key comes from VirtoCommerce:SecureSettings:FingerprintKey; without it, a key is generated once and kept in a hidden setting,
    /// so every instance of the installation shows the same fingerprints.
    /// </summary>
    public class SecureSettingFingerprintProvider : ISecureSettingFingerprintProvider
    {
        private const int FingerprintBytes = 4;
        private const int GeneratedKeyBytes = 32;

        private readonly SecureSettingsOptions _options;
        private readonly ISettingsManager _settingsManager;
        private readonly Lazy<byte[]> _key;

        public SecureSettingFingerprintProvider(IOptions<SecureSettingsOptions> options, ISettingsManager settingsManager)
        {
            _options = options.Value;
            _settingsManager = settingsManager;
            _key = new Lazy<byte[]>(LoadKey, LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public virtual string GetFingerprint(string value)
        {
            if (!_options.FingerprintEnabled || string.IsNullOrEmpty(value))
            {
                return null;
            }

            // JSON value providers are synchronous; the key is loaded once and then served from memory
            var hash = HMACSHA256.HashData(_key.Value, Encoding.UTF8.GetBytes(value));

            return Convert.ToHexStringLower(hash, 0, FingerprintBytes);
        }

        protected virtual byte[] LoadKey()
        {
            if (!string.IsNullOrEmpty(_options.FingerprintKey))
            {
                return SHA256.HashData(Encoding.UTF8.GetBytes(_options.FingerprintKey));
            }

            var descriptor = PlatformConstants.Settings.Security.SecureSettingsFingerprintKey;
            var stored = _settingsManager.GetValue<string>(descriptor);

            if (string.IsNullOrEmpty(stored))
            {
                _settingsManager.SetValue(descriptor.Name, Convert.ToBase64String(RandomNumberGenerator.GetBytes(GeneratedKeyBytes)));

                // read back: when instances start together, all of them use the key that was saved last
                stored = _settingsManager.GetValue<string>(descriptor);
            }

            return SHA256.HashData(Encoding.UTF8.GetBytes(stored));
        }
    }
}
