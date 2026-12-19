using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Json;
using VirtoCommerce.Platform.Core.JsonConverters;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Web.Controllers.Api;
using VirtoCommerce.Platform.Web.Json;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Json
{
    [Trait("Category", "Unit")]
    public class SecureSettingsOutputTests
    {
        private const string Secret = "sk_live_real_secret";

        [Fact]
        public void Output_SecureStringValue_IsMasked()
        {
            var json = SerializeForOutput(SecureEntry(Secret));

            Assert.Equal(SecureSettingValues.Mask, (string)json["value"]);
            Assert.DoesNotContain(Secret, json.ToString());
        }

        [Fact]
        public void Output_SecureStringDefaultValue_IsMasked()
        {
            var entry = SecureEntry(null);
            entry.DefaultValue = Secret;

            var json = SerializeForOutput(entry);

            Assert.Equal(SecureSettingValues.Mask, (string)json["defaultValue"]);
            Assert.DoesNotContain(Secret, json.ToString());
        }

        [Fact]
        public void Output_SecureStringWithoutValue_StaysEmpty()
        {
            Assert.Null(SerializeForOutput(SecureEntry(null))["value"]);
            Assert.Equal(string.Empty, (string)SerializeForOutput(SecureEntry(string.Empty))["value"]);
        }

        [Fact]
        public void Output_OtherValueTypes_AreNotMasked()
        {
            var entry = new ObjectSettingEntry { Name = "Plain", ValueType = SettingValueType.ShortText, Value = "visible" };

            var json = SerializeForOutput(entry);

            Assert.Equal("visible", (string)json["value"]);
            Assert.Null(json["valueFingerprint"]);
        }

        [Fact]
        public void Output_SecureStringInsideEntitySettings_IsMasked()
        {
            var owner = new SettingsOwner { Id = "pm1", Settings = [SecureEntry(Secret)] };

            var json = SerializeForOutput(owner);

            Assert.Equal(SecureSettingValues.Mask, (string)json["settings"][0]["value"]);
            Assert.DoesNotContain(Secret, json.ToString());
        }

        [Fact]
        public void Output_DoesNotChangeTheSerializedObject()
        {
            var entry = SecureEntry(Secret);

            SerializeForOutput(entry);

            Assert.Equal(Secret, entry.Value);
            Assert.Null(entry.ValueFingerprint);
        }

        [Fact]
        public void Output_Fingerprint_IsStableAndDiffersByValue()
        {
            var first = (string)SerializeForOutput(SecureEntry(Secret))["valueFingerprint"];
            var again = (string)SerializeForOutput(SecureEntry(Secret))["valueFingerprint"];
            var other = (string)SerializeForOutput(SecureEntry("another-secret"))["valueFingerprint"];

            Assert.Equal(8, first.Length);
            Assert.Equal(first, again);
            Assert.NotEqual(first, other);
        }

        [Fact]
        public void Output_FingerprintDisabled_IsOmitted()
        {
            var json = SerializeForOutput(SecureEntry(Secret), fingerprints: new FakeFingerprintProvider(enabled: false));

            Assert.Null(json["valueFingerprint"]);
            Assert.Equal(SecureSettingValues.Mask, (string)json["value"]);
        }

        [Fact]
        public void InputSerializer_UsedForExport_KeepsRealValue()
        {
            var (jsonOptions, _) = CreateSettings(new FakeFingerprintProvider());

            // the singleton JsonSerializer that export and import use is built from these settings
            var serializer = JsonSerializer.Create(jsonOptions.SerializerSettings);
            var json = JObject.FromObject(SecureEntry(Secret), serializer);

            Assert.Equal(Secret, (string)json["value"]);
            Assert.Null(json["valueFingerprint"]);
        }

        [Fact]
        public void InputSerializer_ReadsMaskAsText()
        {
            var (jsonOptions, _) = CreateSettings(new FakeFingerprintProvider());
            var body = $"{{\"name\":\"Secret\",\"valueType\":\"SecureString\",\"value\":\"{SecureSettingValues.Mask}\"}}";

            var entry = JsonConvert.DeserializeObject<ObjectSettingEntry>(body, jsonOptions.SerializerSettings);

            Assert.True(SecureSettingValues.IsMask(entry.Value));
        }

        [Fact]
        public void PostConfigure_KeepsAddedConvertersShared()
        {
            var (jsonOptions, output) = CreateSettings(new FakeFingerprintProvider());

            // modules add converters to the MVC options after start-up; the output settings must still see them
            var converter = new Mock<JsonConverter>().Object;
            jsonOptions.SerializerSettings.Converters.Add(converter);

            Assert.Contains(converter, output.Converters);
            Assert.NotSame(jsonOptions.SerializerSettings.ContractResolver, output.ContractResolver);
        }

        [Fact]
        public async Task GetArrayAsync_SecureStringSetting_ReturnsMask()
        {
            var settingsManager = new Mock<ISettingsManager>();
            settingsManager
                .Setup(x => x.GetObjectSettingAsync("Secret", null, null))
                .ReturnsAsync(SecureEntry(Secret));
            var controller = new SettingController(settingsManager.Object, Mock.Of<ISettingsSearchService>());

            var result = await controller.GetArrayAsync("Secret");

            var values = Assert.IsType<object[]>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Equal([SecureSettingValues.Mask], values);
        }

        [Fact]
        public async Task GetArrayAsync_OtherSetting_ReturnsValue()
        {
            var settingsManager = new Mock<ISettingsManager>();
            settingsManager
                .Setup(x => x.GetObjectSettingAsync("Plain", null, null))
                .ReturnsAsync(new ObjectSettingEntry { Name = "Plain", ValueType = SettingValueType.ShortText, Value = "visible" });
            var controller = new SettingController(settingsManager.Object, Mock.Of<ISettingsSearchService>());

            var result = await controller.GetArrayAsync("Plain");

            var values = Assert.IsType<object[]>(Assert.IsType<OkObjectResult>(result.Result).Value);
            Assert.Equal(["visible"], values);
        }

        [Fact]
        public async Task SettingsV2_TenantValues_MasksSecureStringValues()
        {
            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["Secret"] = Secret,
                ["EmptySecret"] = string.Empty,
                ["Plain"] = "visible",
            };
            var propertyService = new Mock<ISettingsPropertyService>();
            propertyService.Setup(x => x.GetValuesAsync("Store", "s1", false, null)).ReturnsAsync(values);
            var registrar = new Mock<ISettingsRegistrar>();
            registrar.Setup(x => x.AllRegisteredSettings).Returns(
            [
                new SettingDescriptor { Name = "Secret", ValueType = SettingValueType.SecureString },
                new SettingDescriptor { Name = "EmptySecret", ValueType = SettingValueType.SecureString },
                new SettingDescriptor { Name = "Plain", ValueType = SettingValueType.ShortText },
            ]);
            var controller = new SettingsV2Controller(propertyService.Object, null)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        RequestServices = new ServiceCollection().AddSingleton(registrar.Object).BuildServiceProvider(),
                    },
                },
            };

            var result = await controller.GetTenantValues("Store", "s1");

            var json = Assert.IsType<JsonResult>(result);
            var body = Assert.IsType<Dictionary<string, object>>(json.Value);
            Assert.Equal(SecureSettingValues.Mask, body["Secret"]);
            Assert.Equal(string.Empty, body["EmptySecret"]);
            Assert.Equal("visible", body["Plain"]);
        }

        [Fact]
        public void Output_SchemaDefaultOfSecureString_IsMasked()
        {
            var schema = new SettingPropertySchema { Name = "Secret", ValueType = SettingValueType.SecureString, DefaultValue = Secret };

            var json = SerializeForOutput(schema);

            Assert.Equal(SecureSettingValues.Mask, (string)json["defaultValue"]);
        }

        private static ObjectSettingEntry SecureEntry(string value)
        {
            return new ObjectSettingEntry { Name = "Secret", ValueType = SettingValueType.SecureString, Value = value };
        }

        private static JObject SerializeForOutput(object value, ISecureSettingFingerprintProvider fingerprints = null)
        {
            var (_, output) = CreateSettings(fingerprints ?? new FakeFingerprintProvider());
            return JObject.FromObject(value, JsonSerializer.Create(output));
        }

        // the same wiring as Startup: MVC options, output settings copied from them, then the secure-settings post-configuration
        private static (MvcNewtonsoftJsonOptions, OutputJsonSerializerSettings) CreateSettings(ISecureSettingFingerprintProvider fingerprints)
        {
            var jsonOptions = new MvcNewtonsoftJsonOptions();
            jsonOptions.SerializerSettings.ContractResolver = new PolymorphJsonContractResolver();
            jsonOptions.SerializerSettings.NullValueHandling = NullValueHandling.Ignore;

            var output = new OutputJsonSerializerSettings();
            output.CopyFrom(jsonOptions.SerializerSettings);

            new SecureSettingsOutputConfiguration(fingerprints, NullLogger<SecureSettingsOutputConfiguration>.Instance)
                .PostConfigure(null, output);

            return (jsonOptions, output);
        }

        private sealed class SettingsOwner : Entity, IHasSettings
        {
            public string TypeName => nameof(SettingsOwner);

            public ICollection<ObjectSettingEntry> Settings { get; set; }
        }

        private sealed class FakeFingerprintProvider(bool enabled = true) : ISecureSettingFingerprintProvider
        {
            public string GetFingerprint(string value)
            {
                return enabled ? Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..8] : null;
            }
        }
    }
}
