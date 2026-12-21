using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.Platform.Core.JsonConverters;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Web.Json;

/// <summary>
/// The contract resolver of API responses. It writes the value of a <see cref="SettingValueType.SecureString"/> setting
/// as <see cref="SecureSettingValues.Mask"/> and adds its fingerprint. The serialized object is not changed,
/// and the serializer that export and import use is not affected.
/// </summary>
public class SecureSettingsContractResolver : PolymorphJsonContractResolver
{
    private readonly ISecureSettingFingerprintProvider _fingerprintProvider;

    // CamelCasePropertyNamesContractResolver caches contracts statically for all instances of a resolver type;
    // setting contracts hold this instance's fingerprint provider, so they are cached per instance
    private readonly ConcurrentDictionary<Type, JsonContract> _settingContracts = new();

    public SecureSettingsContractResolver(ISecureSettingFingerprintProvider fingerprintProvider)
    {
        _fingerprintProvider = fingerprintProvider;
    }

    public override JsonContract ResolveContract(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return typeof(ObjectSettingEntry).IsAssignableFrom(type)
            ? _settingContracts.GetOrAdd(type, CreateContract)
            : base.ResolveContract(type);
    }

    protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization memberSerialization)
    {
        var properties = base.CreateProperties(type, memberSerialization);

        if (typeof(SettingPropertySchema).IsAssignableFrom(type))
        {
            foreach (var property in properties.Where(x => x.UnderlyingName == nameof(SettingPropertySchema.DefaultValue)))
            {
                property.ValueProvider = new MaskedValueProvider(property.ValueProvider);
            }

            return properties;
        }

        if (!typeof(ObjectSettingEntry).IsAssignableFrom(type))
        {
            return properties;
        }

        IValueProvider valueProvider = null;

        foreach (var property in properties)
        {
            switch (property.UnderlyingName)
            {
                case nameof(ObjectSettingEntry.Value):
                    valueProvider = property.ValueProvider;
                    property.ValueProvider = new MaskedValueProvider(property.ValueProvider);
                    break;
                case nameof(ObjectSettingEntry.DefaultValue):
                    property.ValueProvider = new MaskedValueProvider(property.ValueProvider);
                    break;
            }
        }

        foreach (var property in properties)
        {
            if (property.UnderlyingName == nameof(ObjectSettingEntry.ValueFingerprint) && valueProvider != null)
            {
                property.ValueProvider = new FingerprintValueProvider(property.ValueProvider, valueProvider, _fingerprintProvider);
            }
        }

        return properties;
    }

    private static bool HasSecureValue(object target, object value)
    {
        var isSecure = target switch
        {
            SettingDescriptor descriptor => SecureSettingValues.IsSecure(descriptor),
            SettingPropertySchema schema => schema.ValueType == SettingValueType.SecureString,
            _ => false,
        };

        return isSecure && SecureSettingValues.HasValue(value);
    }

    private sealed class MaskedValueProvider(IValueProvider inner) : IValueProvider
    {
        public object GetValue(object target)
        {
            var value = inner.GetValue(target);
            return HasSecureValue(target, value) ? SecureSettingValues.Mask : value;
        }

        public void SetValue(object target, object value)
        {
            inner.SetValue(target, value);
        }
    }

    private sealed class FingerprintValueProvider(IValueProvider inner, IValueProvider valueProvider, ISecureSettingFingerprintProvider fingerprintProvider) : IValueProvider
    {
        public object GetValue(object target)
        {
            var value = valueProvider.GetValue(target);
            return HasSecureValue(target, value) && !SecureSettingValues.IsMask(value)
                ? fingerprintProvider?.GetFingerprint(Convert.ToString(value, CultureInfo.InvariantCulture))
                : null;
        }

        public void SetValue(object target, object value)
        {
            inner.SetValue(target, value);
        }
    }
}
