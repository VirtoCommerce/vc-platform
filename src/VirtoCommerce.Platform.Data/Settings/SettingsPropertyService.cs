using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Data.Settings
{
    public class SettingsPropertyService : ISettingsPropertyService
    {
        private readonly ISettingsManager _settingsManager;
        private readonly ISettingsOverrideProvider _overrideProvider;

        public SettingsPropertyService(
            ISettingsManager settingsManager,
            ISettingsOverrideProvider overrideProvider)
        {
            _settingsManager = settingsManager;
            _overrideProvider = overrideProvider;
        }

        public Task<IReadOnlyList<SettingPropertySchema>> GetSchemaAsync(
            SettingsPropertySearchCriteria criteria,
            string tenantType = null)
        {
            ArgumentNullException.ThrowIfNull(criteria);

            var query = _settingsManager.AllRegisteredSettings.AsQueryable();

            // Filter out hidden settings
            query = query.Where(x => !x.IsHidden);

            // Filter by module
            if (!string.IsNullOrEmpty(criteria.ModuleId))
            {
                query = query.Where(x => x.ModuleId == criteria.ModuleId);
            }

            // Build type assignment map once (needed for both filtering and schema mapping)
            var typeAssignments = _settingsManager.GetSettingTypeAssignments();

            if (!string.IsNullOrEmpty(tenantType))
            {
                // Tenant scope: only settings registered for that type
                var typeSettings = _settingsManager.GetSettingsForType(tenantType);
                var typeSettingNames = new HashSet<string>(typeSettings.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
                query = query.Where(x => typeSettingNames.Contains(x.Name));
            }

            // Keyword search
            if (!string.IsNullOrEmpty(criteria.Keyword))
            {
                var keyword = criteria.Keyword;
                query = query.Where(x =>
                    (x.Name != null && x.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                    (x.DisplayName != null && x.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase)) ||
                    (x.GroupName != null && x.GroupName.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
            }

            // Sort by group then name
            query = query.OrderBy(x => x.GroupName).ThenBy(x => x.Name);

            var result = query.Select(descriptor => MapToSchema(descriptor, tenantType, typeAssignments)).ToList();

            return Task.FromResult<IReadOnlyList<SettingPropertySchema>>(result);
        }

        public async Task<Dictionary<string, object>> GetValuesAsync(
            string tenantType = null,
            string tenantId = null,
            bool modifiedOnly = false,
            string moduleId = null)
        {
            var descriptors = GetDescriptors(tenantType);

            // Server-side moduleId filter so callers (notably the
            // useModuleSettings composable) can read+use a single module's
            // values in one round-trip without a follow-up /schema?moduleId=…
            // fetch just to narrow the response. Mirrors the same filter on
            // GetSchemaAsync (lines 36-40).
            if (!string.IsNullOrEmpty(moduleId))
            {
                descriptors = descriptors.Where(x => x.ModuleId == moduleId);
            }

            var descriptorList = descriptors.ToList();
            var names = descriptorList.Select(x => x.Name).ToArray();
            var descriptorsByName = descriptorList.ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase);

            var settings = await _settingsManager.GetObjectSettingsAsync(names, tenantType, tenantId);
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            foreach (var setting in settings)
            {
                descriptorsByName.TryGetValue(setting.Name, out var descriptor);

                if (TryResolveValue(setting, descriptor, modifiedOnly, out var value))
                {
                    result[setting.Name] = value;
                }
            }

            return result;
        }

        private static bool TryResolveValue(ObjectSettingEntry setting, SettingDescriptor descriptor, bool modifiedOnly, out object value)
        {
            return setting.IsDictionary
                ? TryResolveDictionaryValue(setting, descriptor, modifiedOnly, out value)
                : TryResolveScalarValue(setting, modifiedOnly, out value);
        }

        private static bool TryResolveDictionaryValue(ObjectSettingEntry setting, SettingDescriptor descriptor, bool modifiedOnly, out object value)
        {
            if (modifiedOnly && ArrayValuesEqual(setting.AllowedValues, descriptor?.AllowedValues))
            {
                value = null;
                return false;
            }

            value = setting.AllowedValues ?? [];
            return true;
        }

        private static bool TryResolveScalarValue(ObjectSettingEntry setting, bool modifiedOnly, out object value)
        {
            var effectiveValue = setting.Value ?? setting.DefaultValue;

            if (modifiedOnly)
            {
                // Only include if value differs from default
                if (ValuesEqual(effectiveValue, setting.DefaultValue))
                {
                    value = null;
                    return false;
                }

                value = setting.Value;
                return true;
            }

            value = effectiveValue;
            return true;
        }

        public async Task SaveValuesAsync(
            Dictionary<string, object> values,
            string tenantType = null,
            string tenantId = null,
            bool replaceAll = false)
        {
            ArgumentNullException.ThrowIfNull(values);

            var allDescriptors = _settingsManager.AllRegisteredSettings
                .ToDictionary(x => x.Name, x => x, StringComparer.OrdinalIgnoreCase);

            var typeAssignments = _settingsManager.GetSettingTypeAssignments();
            var settingsToSave = values
                .Select(kvp => BuildSettingEntry(kvp.Key, kvp.Value, allDescriptors, typeAssignments, tenantType, tenantId))
                .ToList();

            if (!replaceAll)
            {
                if (settingsToSave.Count > 0)
                {
                    await _settingsManager.SaveObjectSettingsAsync(settingsToSave);
                }

                return;
            }

            var incomingNames = new HashSet<string>(values.Keys, StringComparer.OrdinalIgnoreCase);
            var settingsToReset = await ResolveSettingsToResetAsync(tenantType, tenantId, allDescriptors, incomingNames);

            if (settingsToSave.Count > 0 || settingsToReset.Count > 0)
            {
                // One change: it is checked in its final state, and a refusal leaves everything as it was
                await _settingsManager.ReplaceObjectSettingsAsync(settingsToSave, settingsToReset);
            }
        }

        private static ObjectSettingEntry BuildSettingEntry(
            string name,
            object rawValue,
            Dictionary<string, SettingDescriptor> allDescriptors,
            IDictionary<string, string[]> typeAssignments,
            string tenantType,
            string tenantId)
        {
            if (!allDescriptors.TryGetValue(name, out var descriptor))
            {
                throw new InvalidOperationException($"Unknown setting: '{name}'");
            }

            // Validate scope: a tenant-scoped value is accepted only for a setting registered for that tenant type
            // (e.g. the user's own "me" values accept user profile settings, not store settings),
            // and global-only settings should not be saved with a tenant scope
            if (!string.IsNullOrEmpty(tenantType) &&
                (!typeAssignments.TryGetValue(name, out var assignedTypes) ||
                 !assignedTypes.Contains(tenantType, StringComparer.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException($"Setting '{name}' is not registered for tenant type '{tenantType}'");
            }

            var entry = new ObjectSettingEntry(descriptor)
            {
                ObjectType = tenantType,
                ObjectId = tenantId
            };

            if (descriptor.IsDictionary)
            {
                entry.AllowedValues = ConvertArrayValue(rawValue, descriptor.ValueType);
            }
            else
            {
                entry.Value = ConvertValue(rawValue, descriptor.ValueType);
            }

            return entry;
        }

        private async Task<List<ObjectSettingEntry>> ResolveSettingsToResetAsync(
            string tenantType,
            string tenantId,
            Dictionary<string, SettingDescriptor> allDescriptors,
            HashSet<string> incomingNames)
        {
            var currentModified = await GetValuesAsync(tenantType, tenantId, modifiedOnly: true);
            var settingsToReset = new List<ObjectSettingEntry>();

            foreach (var name in currentModified.Keys)
            {
                if (incomingNames.Contains(name) || !allDescriptors.TryGetValue(name, out var descriptor))
                {
                    continue;
                }

                settingsToReset.Add(new ObjectSettingEntry(descriptor) { ObjectType = tenantType, ObjectId = tenantId });
            }

            return settingsToReset;
        }

        private IEnumerable<SettingDescriptor> GetDescriptors(string tenantType)
        {
            if (!string.IsNullOrEmpty(tenantType))
            {
                return _settingsManager.GetSettingsForType(tenantType)
                    .Where(x => !x.IsHidden);
            }

            // Global scope
            return _settingsManager.AllRegisteredSettings.Where(x => !x.IsHidden);
        }

        private SettingPropertySchema MapToSchema(
            SettingDescriptor descriptor,
            string tenantType,
            IDictionary<string, string[]> typeAssignments)
        {
            var isReadOnly = _overrideProvider.TryGetCurrentValue(descriptor, tenantType, null, out _);

            return new SettingPropertySchema
            {
                Name = descriptor.Name,
                DisplayName = descriptor.DisplayName,
                GroupName = descriptor.GroupName,
                ModuleId = descriptor.ModuleId,
                ValueType = descriptor.ValueType,
                DefaultValue = descriptor.DefaultValue,
                AllowedValues = descriptor.AllowedValues,
                IsRequired = descriptor.IsRequired,
                IsReadOnly = isReadOnly,
                IsDictionary = descriptor.IsDictionary,
                IsLocalizable = descriptor.IsLocalizable,
                RestartRequired = descriptor.RestartRequired,
                AssignedToTenants = typeAssignments.TryGetValue(descriptor.Name, out var types) ? types : []
            };
        }

        private static bool ValuesEqual(object current, object defaultValue)
        {
            if (current == null && defaultValue == null)
            {
                return true;
            }

            if (current == null || defaultValue == null)
            {
                return false;
            }

            return string.Equals(
                current.ToString(),
                defaultValue.ToString(),
                StringComparison.Ordinal);
        }

        private static object ConvertValue(object value, SettingValueType valueType)
        {
            if (value == null)
            {
                return null;
            }

            // Newtonsoft.Json (used by platform via AddNewtonsoftJson) deserializes
            // Dictionary<string, object> values as JValue/JToken.
            // Unwrap and return the correctly typed value directly.
            // Important: we must return here, not fall through to the final switch,
            // because JToken integers are extracted as long and Convert.ToInt32()
            // would throw OverflowException for values exceeding Int32.MaxValue.
            if (value is JToken jToken)
            {
                return jToken.Type switch
                {
                    JTokenType.Null or JTokenType.None => null,
                    JTokenType.Boolean => jToken.Value<bool>(),
                    JTokenType.Integer => valueType switch
                    {
                        SettingValueType.Integer or SettingValueType.PositiveInteger => jToken.Value<int>(),
                        SettingValueType.Decimal => jToken.Value<decimal>(),
                        _ => jToken.Value<long>()
                    },
                    JTokenType.Float => jToken.Value<decimal>(),
                    _ => jToken.ToString()
                };
            }

            // System.Text.Json fallback (in case STJ is used in some contexts).
            // JsonElement is a struct so it won't be caught by the null check above.
            if (value is JsonElement jsonElement)
            {
                if (jsonElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    return null;
                }

                return valueType switch
                {
                    SettingValueType.Boolean => jsonElement.GetBoolean(),
                    SettingValueType.Integer or SettingValueType.PositiveInteger => jsonElement.GetInt32(),
                    SettingValueType.Decimal => jsonElement.GetDecimal(),
                    _ => jsonElement.ToString()
                };
            }

            return valueType switch
            {
                SettingValueType.Boolean => Convert.ToBoolean(value),
                SettingValueType.Integer or SettingValueType.PositiveInteger => Convert.ToInt32(value),
                SettingValueType.Decimal => Convert.ToDecimal(value),
                // the v2 API keeps date-like text as sent (SettingValues), so a date setting is parsed here, to UTC as MVC would
                SettingValueType.DateTime when value is string text => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                _ => value.ToString()
            };
        }

        private static object[] ConvertArrayValue(object value, SettingValueType valueType)
        {
            if (value == null)
            {
                return [];
            }

            if (value is JArray jArray)
            {
                return jArray.Select(x => ConvertValue(x, valueType)).ToArray();
            }

            if (value is JsonElement { ValueKind: JsonValueKind.Array } jsonElement)
            {
                return jsonElement.EnumerateArray().Select(x => ConvertValue(x, valueType)).ToArray();
            }

            if (value is IEnumerable enumerable && value is not string)
            {
                return enumerable.Cast<object>().Select(x => ConvertValue(x, valueType)).ToArray();
            }

            return [ConvertValue(value, valueType)];
        }

        private static bool ArrayValuesEqual(object[] current, object[] defaultValues)
        {
            current ??= [];
            defaultValues ??= [];

            if (current.Length != defaultValues.Length)
            {
                return false;
            }

            var currentSorted = current.Select(x => x?.ToString()).OrderBy(x => x, StringComparer.Ordinal);
            var defaultSorted = defaultValues.Select(x => x?.ToString()).OrderBy(x => x, StringComparer.Ordinal);

            return currentSorted.SequenceEqual(defaultSorted, StringComparer.Ordinal);
        }
    }
}
