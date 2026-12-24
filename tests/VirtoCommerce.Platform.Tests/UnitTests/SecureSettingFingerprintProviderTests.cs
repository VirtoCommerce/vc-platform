using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Data.Settings;
using Xunit;

namespace VirtoCommerce.Platform.Tests.UnitTests
{
    [Trait("Category", "Unit")]
    public class SecureSettingFingerprintProviderTests
    {
        private static readonly string KeySettingName = PlatformConstants.Settings.Security.SecureSettingsFingerprintKey.Name;

        [Fact]
        public void GetFingerprint_ConfiguredKey_IsEightHexCharactersAndStable()
        {
            var sut = Create(new SecureSettingsOptions { FingerprintKey = "key-1" }, out _);

            var first = sut.GetFingerprint("secret");

            Assert.Matches("^[0-9a-f]{8}$", first);
            Assert.Equal(first, sut.GetFingerprint("secret"));
            Assert.NotEqual(first, sut.GetFingerprint("secret2"));
            Assert.DoesNotContain("secret", first);
        }

        [Fact]
        public void GetFingerprint_DifferentKeys_GiveDifferentFingerprints()
        {
            var first = Create(new SecureSettingsOptions { FingerprintKey = "key-1" }, out _).GetFingerprint("secret");
            var second = Create(new SecureSettingsOptions { FingerprintKey = "key-2" }, out _).GetFingerprint("secret");

            Assert.NotEqual(first, second);
        }

        [Fact]
        public void GetFingerprint_Disabled_ReturnsNull()
        {
            var sut = Create(new SecureSettingsOptions { FingerprintEnabled = false, FingerprintKey = "key-1" }, out _);

            Assert.Null(sut.GetFingerprint("secret"));
        }

        [Fact]
        public void GetFingerprint_EmptyValue_ReturnsNull()
        {
            var sut = Create(new SecureSettingsOptions { FingerprintKey = "key-1" }, out _);

            Assert.Null(sut.GetFingerprint(string.Empty));
            Assert.Null(sut.GetFingerprint(null));
        }

        [Fact]
        public void GetFingerprint_NoConfiguredKey_GeneratesKeyOnceAndKeepsIt()
        {
            var sut = Create(new SecureSettingsOptions(), out var store);

            var first = sut.GetFingerprint("secret");
            var second = sut.GetFingerprint("secret");

            Assert.Equal(first, second);
            var saved = Assert.Single(store.Saves);
            Assert.False(string.IsNullOrEmpty(saved));

            // another instance of the installation reads the same stored key
            var other = new SecureSettingFingerprintProvider(Options.Create(new SecureSettingsOptions()), store.Manager);
            Assert.Equal(first, other.GetFingerprint("secret"));
            Assert.Single(store.Saves);
        }

        private static SecureSettingFingerprintProvider Create(SecureSettingsOptions options, out KeyStore store)
        {
            store = new KeyStore();
            return new SecureSettingFingerprintProvider(Options.Create(options), store.Manager);
        }

        private sealed class KeyStore
        {
            private string _value;

            public List<string> Saves { get; } = [];

            public ISettingsManager Manager { get; }

            public KeyStore()
            {
                var mock = new Mock<ISettingsManager>();
                mock.Setup(x => x.GetObjectSettingAsync(KeySettingName, null, null))
                    .ReturnsAsync(() => new ObjectSettingEntry(PlatformConstants.Settings.Security.SecureSettingsFingerprintKey) { Value = _value });
                mock.Setup(x => x.SaveObjectSettingsAsync(It.IsAny<IEnumerable<ObjectSettingEntry>>()))
                    .Callback<IEnumerable<ObjectSettingEntry>>(entries =>
                    {
                        _value = (string)entries.Single().Value;
                        Saves.Add(_value);
                    })
                    .Returns(Task.CompletedTask);
                Manager = mock.Object;
            }
        }
    }
}
