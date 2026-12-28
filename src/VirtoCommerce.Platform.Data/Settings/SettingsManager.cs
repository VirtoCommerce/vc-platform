using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Caching;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Events;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Settings.Events;
using VirtoCommerce.Platform.Data.Infrastructure;
using VirtoCommerce.Platform.Data.Model;
using VirtoCommerce.Platform.Data.Repositories;
using VirtoCommerce.Platform.Data.Validators;

namespace VirtoCommerce.Platform.Data.Settings
{
    /// <summary>
    /// Provide next functionality to working with settings
    /// - Load settings meta information from module manifest and database
    /// - Deep load all settings for entity
    /// - Mass update all entity settings
    /// </summary>
    public class SettingsManager : ISettingsManager
    {
        private readonly Func<IPlatformRepository> _repositoryFactory;
        private readonly IPlatformMemoryCache _memoryCache;
        private readonly IDictionary<string, SettingDescriptor> _registeredSettingsByNameDict = new Dictionary<string, SettingDescriptor>(StringComparer.OrdinalIgnoreCase).WithDefaultValue(null);
        private readonly IDictionary<string, IEnumerable<SettingDescriptor>> _registeredTypeSettingsByNameDict = new Dictionary<string, IEnumerable<SettingDescriptor>>(StringComparer.OrdinalIgnoreCase).WithDefaultValue(null);
        private readonly IEventPublisher _eventPublisher;
        private readonly Dictionary<string, ObjectSettingEntry> _fixedSettingsDict;
        private readonly ISettingsOverrideProvider _overrideProvider;
        private readonly ILogger<SettingsManager> _logger;
        private volatile IDictionary<string, string[]> _cachedTypeAssignments;

        public SettingsManager(Func<IPlatformRepository> repositoryFactory,
            IPlatformMemoryCache memoryCache,
            IEventPublisher eventPublisher,
            IOptions<FixedSettings> fixedSettings,
            ISettingsOverrideProvider overrideProvider)
            : this(repositoryFactory, memoryCache, eventPublisher, fixedSettings, overrideProvider, NullLogger<SettingsManager>.Instance)
        {
        }

        public SettingsManager(Func<IPlatformRepository> repositoryFactory,
            IPlatformMemoryCache memoryCache,
            IEventPublisher eventPublisher,
            IOptions<FixedSettings> fixedSettings,
            ISettingsOverrideProvider overrideProvider,
            ILogger<SettingsManager> logger)
        {
            _repositoryFactory = repositoryFactory;
            _memoryCache = memoryCache;
            _eventPublisher = eventPublisher;
            _overrideProvider = overrideProvider;
            _logger = logger ?? NullLogger<SettingsManager>.Instance;

            _fixedSettingsDict = fixedSettings.Value.Settings?.ToDictionary(x => x.Name, x => x, StringComparer.OrdinalIgnoreCase)
                                 ?? new Dictionary<string, ObjectSettingEntry>(StringComparer.OrdinalIgnoreCase);
        }

        #region ISettingsRegistrar Members

        public void RegisterSettingsForType(IEnumerable<SettingDescriptor> settings, string typeName)
        {
            ArgumentNullException.ThrowIfNull(settings);

            var existTypeSettings = _registeredTypeSettingsByNameDict[typeName];
            if (existTypeSettings != null)
            {
                settings = existTypeSettings.Concat(settings).Distinct().ToList();
            }
            _registeredTypeSettingsByNameDict[typeName] = settings;
            _cachedTypeAssignments = null; // invalidate cache
        }

        public IEnumerable<SettingDescriptor> GetSettingsForType(string typeName)
        {
            return _registeredTypeSettingsByNameDict[typeName] ?? [];
        }

        public IDictionary<string, string[]> GetSettingTypeAssignments()
        {
            var cached = _cachedTypeAssignments;
            if (cached != null)
            {
                return cached;
            }

            var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            foreach (var kvp in _registeredTypeSettingsByNameDict)
            {
                var typeName = kvp.Key;
                var settings = kvp.Value ?? [];

                foreach (var setting in settings)
                {
                    if (!result.TryGetValue(setting.Name, out var types))
                    {
                        types = [];
                        result[setting.Name] = types;
                    }
                    types.Add(typeName);
                }
            }

            cached = result.ToDictionary(x => x.Key, x => x.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            _cachedTypeAssignments = cached;
            return cached;
        }

        public IEnumerable<SettingDescriptor> AllRegisteredSettings => _registeredSettingsByNameDict.Values;

        public void RegisterSettings(IEnumerable<SettingDescriptor> settings, string moduleId = null)
        {
            ArgumentNullException.ThrowIfNull(settings);

            foreach (var setting in settings)
            {
                setting.ModuleId = moduleId;
                _registeredSettingsByNameDict[setting.Name] = setting;
            }
        }

        #endregion ISettingsRegistrar Members

        #region ISettingsManager Members

        public virtual async Task<ObjectSettingEntry> GetObjectSettingAsync(string name, string objectType = null, string objectId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);

            return (await GetObjectSettingsAsync([name], objectType, objectId)).FirstOrDefault();
        }

        public virtual async Task<IEnumerable<ObjectSettingEntry>> GetObjectSettingsAsync(IEnumerable<string> names, string objectType = null, string objectId = null)
        {
            ArgumentNullException.ThrowIfNull(names);

            var settingNames = names as string[] ?? names.ToArray();

            // Cache each setting under its own per-name entry (prefix scoped by objectType/objectId) rather than one
            // entry per requested name-set. Distinct single-name reads issued concurrently (e.g. the OrderChangedEvent
            // handler fan-out) then share the per-prefix load lock and serialize into brief loads instead of piling up
            // as concurrent cold-cache DB reads of the same hot PlatformSetting partition.
            var keyPrefix = CacheKey.With(GetType(), "GetSettingByNamesAsync", objectType, objectId);

            var loadedSettings = await _memoryCache.GetOrLoadByIdsAsync<ObjectSettingEntry>(
                keyPrefix,
                settingNames,
                objectSetting => objectSetting.Name,
                async missingNames =>
                {
                    var dbStoredSettings = new List<SettingEntity>();

                    //Try to load setting value from DB
                    using (var repository = _repositoryFactory())
                    {
                        repository.DisableChangesTracking();
                        //try to load setting from db
                        dbStoredSettings.AddRange(await repository.GetObjectSettingsByNamesAsync(missingNames.ToArray(), objectType, objectId));
                    }

                    var loaded = new List<ObjectSettingEntry>(missingNames.Count);
                    foreach (var name in missingNames)
                    {
                        var objectSetting = _fixedSettingsDict.ContainsKey(name)
                            ? GetFixedSetting(name)
                            : GetSettingWithOverrides(name, dbStoredSettings, objectType, objectId);

                        loaded.Add(objectSetting);
                    }

                    return loaded;
                },
                (options, name, objectSetting) =>
                {
                    //Add cache expiration token for setting
                    if (objectSetting != null)
                    {
                        options.AddExpirationToken(SettingsCacheRegion.CreateChangeToken(objectSetting));
                    }
                });

            return loadedSettings;
        }

        public virtual async Task RemoveObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            ArgumentNullException.ThrowIfNull(objectSettings);

            var settingEntries = objectSettings as ObjectSettingEntry[] ?? objectSettings.ToArray();
            List<GenericChangedEntry<ObjectSettingEntry>> changedEntries;

            using (var repository = _repositoryFactory())
            {
                changedEntries = await ApplyRemovalsAsync(repository, settingEntries);

                if (changedEntries.Count > 0)
                {
                    await _eventPublisher.Publish(new ObjectSettingChangingEvent(changedEntries));
                }

                await repository.UnitOfWork.CommitAsync();
            }

            ClearCache(settingEntries);

            if (changedEntries.Count > 0)
            {
                await _eventPublisher.Publish(new ObjectSettingChangedEvent(changedEntries));
            }
        }

        public virtual Task SaveObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            ArgumentNullException.ThrowIfNull(objectSettings);

            return SaveChangesAsync(objectSettings, []);
        }

        public virtual Task ReplaceObjectSettingsAsync(IEnumerable<ObjectSettingEntry> settingsToSave, IEnumerable<ObjectSettingEntry> settingsToRemove)
        {
            ArgumentNullException.ThrowIfNull(settingsToSave);
            ArgumentNullException.ThrowIfNull(settingsToRemove);

            return SaveChangesAsync(settingsToSave, settingsToRemove.ToArray());
        }

        public virtual Task CheckObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            ArgumentNullException.ThrowIfNull(objectSettings);

            return CheckChangesAsync(objectSettings);
        }

        #endregion ISettingsManager Members

        private async Task CheckChangesAsync(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            var (settings, forcedSettings) = GetSettingsToSave(objectSettings);

            // The changes are applied to the entities of this repository only and never committed
            using var repository = _repositoryFactory();
            var changedEntries = await ApplyChangesAsync(repository, settings, forcedSettings);

            await _eventPublisher.Publish(new ObjectSettingChangingEvent(changedEntries));
        }

        private async Task SaveChangesAsync(IEnumerable<ObjectSettingEntry> settingsToSave, ObjectSettingEntry[] settingsToRemove)
        {
            var (settings, forcedSettings) = GetSettingsToSave(settingsToSave);
            List<GenericChangedEntry<ObjectSettingEntry>> changedEntries;

            using (var repository = _repositoryFactory())
            {
                changedEntries = await ApplyChangesAsync(repository, settings, forcedSettings);
                changedEntries.AddRange(await ApplyRemovalsAsync(repository, settingsToRemove));

                await _eventPublisher.Publish(new ObjectSettingChangingEvent(changedEntries));

                await repository.UnitOfWork.CommitAsync();
            }

            ClearCache([.. settings, .. forcedSettings, .. settingsToRemove]);

            await _eventPublisher.Publish(new ObjectSettingChangedEvent(changedEntries));
        }

        private async Task<List<GenericChangedEntry<ObjectSettingEntry>>> ApplyRemovalsAsync(IPlatformRepository repository, ObjectSettingEntry[] objectSettings)
        {
            var changedEntries = new List<GenericChangedEntry<ObjectSettingEntry>>();

            foreach (var objectSetting in objectSettings)
            {
                var dbSetting = await repository.Settings
                    .Include(x => x.SettingValues)
                    .FirstOrDefaultAsync(x => x.Name == objectSetting.Name && x.ObjectType == objectSetting.ObjectType && x.ObjectId == objectSetting.ObjectId);

                if (dbSetting != null)
                {
                    // The caller names the setting; the event carries the value that was stored
                    var descriptor = _registeredSettingsByNameDict[objectSetting.Name];
                    var oldEntry = descriptor == null ? objectSetting : dbSetting.ToModel(new ObjectSettingEntry(descriptor));
                    repository.Remove(dbSetting);
                    changedEntries.Add(new GenericChangedEntry<ObjectSettingEntry>(oldEntry, EntryState.Deleted));
                }
            }

            return changedEntries;
        }

        private (ObjectSettingEntry[] Settings, ObjectSettingEntry[] ForcedSettings) GetSettingsToSave(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            // Ignore unregistered settings, fixed settings, settings without values,
            // and secret settings sent back with the placeholder that API responses carry instead of their value
            var settings = objectSettings
                .Where(x => _registeredSettingsByNameDict.ContainsKey(x.Name) &&
                            !_fixedSettingsDict.ContainsKey(x.Name) &&
                            x.ItHasValues &&
                            !IsUnchangedSecureValue(x))
                .ToArray();

            // If a setting is forced by configuration, ignore incoming value and restore to config
            // by removing any persisted DB override for that scope.
            // This makes "Save" idempotent and admin-friendly (no errors, value simply stays as configured).
            var forcedSettings = Array.Empty<ObjectSettingEntry>();
            if (_overrideProvider != null && settings.Length != 0)
            {
                forcedSettings = settings
                    .Where(s =>
                    {
                        var descriptor = _registeredSettingsByNameDict[s.Name];
                        return descriptor != null && _overrideProvider.TryGetCurrentValue(descriptor, s.ObjectType, s.ObjectId, out _);
                    })
                    .ToArray();

                if (forcedSettings.Length != 0)
                {
                    settings = settings.Except(forcedSettings).ToArray();
                }
            }

            return (settings, forcedSettings);
        }

        private async Task<List<GenericChangedEntry<ObjectSettingEntry>>> ApplyChangesAsync(
            IPlatformRepository repository,
            ObjectSettingEntry[] settings,
            ObjectSettingEntry[] forcedSettings)
        {
            var changedEntries = new List<GenericChangedEntry<ObjectSettingEntry>>();

            // First: restore forced settings by deleting any DB overrides for that scope
            changedEntries.AddRange(await ApplyRemovalsAsync(repository, forcedSettings));

            // Only the saved objects' rows, one object at a time: by name alone, a per-object setting (e.g. a user's) would load
            // every object's row for that name. The match below compares Name, ObjectType and ObjectId, so those couldn't match anyway.
            var alreadyExistDbSettings = new List<SettingEntity>();
            foreach (var scope in settings.GroupBy(x => (x.ObjectType, x.ObjectId)))
            {
                var names = scope.Select(x => x.Name).Distinct().ToArray();
                alreadyExistDbSettings.AddRange(await repository.GetObjectSettingsByNamesAsync(names, scope.Key.ObjectType, scope.Key.ObjectId));
            }

            var validator = new ObjectSettingEntryValidator();

            foreach (var setting in settings)
            {
                var settingDescriptor = _registeredSettingsByNameDict[setting.Name];

                if (!(await validator.ValidateAsync(setting)).IsValid)
                {
                    throw new PlatformException($"Setting with name {setting.Name} is invalid");
                }

                // We need to convert resulting DB entities to model. Use ValueObject.Equals to find already saved setting entity from passed setting
                var originalEntity = alreadyExistDbSettings.FirstOrDefault(x =>
                    x.Name.EqualsIgnoreCase(setting.Name) &&
                    x.ToModel(new ObjectSettingEntry(settingDescriptor)).Equals(setting));

                var modifiedEntity = AbstractTypeFactory<SettingEntity>.TryCreateInstance().FromModel(setting);

                if (originalEntity != null)
                {
                    var oldEntry = originalEntity.ToModel(new ObjectSettingEntry(settingDescriptor));

                    modifiedEntity.Patch(originalEntity);

                    var newEntry = originalEntity.ToModel(new ObjectSettingEntry(settingDescriptor));
                    changedEntries.Add(new GenericChangedEntry<ObjectSettingEntry>(newEntry, oldEntry, EntryState.Modified));
                }
                else
                {
                    repository.Add(modifiedEntity);
                    changedEntries.Add(new GenericChangedEntry<ObjectSettingEntry>(setting, EntryState.Added));
                }
            }

            return changedEntries;
        }

        /// <summary>
        /// A secret setting whose value is the API placeholder keeps the value already stored.
        /// The registered descriptor decides whether the setting is secret, not the value type in the request.
        /// </summary>
        protected virtual bool IsUnchangedSecureValue(ObjectSettingEntry setting)
        {
            return SecureSettingValues.IsSecure(_registeredSettingsByNameDict[setting.Name]) && SecureSettingValues.IsMask(setting.Value);
        }

        protected virtual void ClearCache(IEnumerable<ObjectSettingEntry> objectSettings)
        {
            //Clear setting from cache
            foreach (var setting in objectSettings)
            {
                SettingsCacheRegion.ExpireSetting(setting);
            }
        }

        protected virtual ObjectSettingEntry GetRegularSetting(string name, List<SettingEntity> dbStoredSettings, string objectType, string objectId)
        {
            var settingDescriptor = _registeredSettingsByNameDict[name];
            if (settingDescriptor == null)
            {
                throw new PlatformException($"Setting with name {name} is not registered");
            }

            var objectSetting = new ObjectSettingEntry(settingDescriptor)
            {
                ObjectType = objectType,
                ObjectId = objectId
            };
            var dbSetting = dbStoredSettings.FirstOrDefault(x => x.Name.EqualsIgnoreCase(name));
            if (dbSetting != null)
            {
                WarnOnValueTypeDrift(dbSetting, settingDescriptor, objectType, objectId);
                objectSetting = dbSetting.ToModel(objectSetting);
            }

            return objectSetting;
        }

        private void WarnOnValueTypeDrift(SettingEntity dbSetting, SettingDescriptor descriptor, string objectType, string objectId)
        {
            var declaredValueType = descriptor.ValueType.ToString();

            var storedValueTypes = dbSetting.SettingValues
                .Select(x => x.ValueType)
                .Where(x => !x.EqualsIgnoreCase(declaredValueType))
                .Distinct()
                .ToArray();

            if (storedValueTypes.Length != 0)
            {
                _logger.LogWarning(
                    "Setting '{SettingName}' (ObjectType: {ObjectType}, ObjectId: {ObjectId}) has value(s) stored as '{StoredValueType}' but is registered as '{DeclaredValueType}'. The stored value is coerced to the registered type; correct or remove the persisted value to clear this warning.",
                    descriptor.Name, objectType, objectId, string.Join(", ", storedValueTypes), declaredValueType);
            }
        }

        protected virtual ObjectSettingEntry GetSettingWithOverrides(string name, List<SettingEntity> dbStoredSettings, string objectType, string objectId)
        {
            var settingDescriptor = _registeredSettingsByNameDict[name];
            if (settingDescriptor == null)
            {
                throw new PlatformException($"Setting with name {name} is not registered");
            }

            ObjectSettingEntry objectSetting;

            // Forced override from config wins (read-only)
            if (_overrideProvider != null &&
                _overrideProvider.TryGetCurrentValue(settingDescriptor, objectType, objectId, out var forcedValue))
            {
                objectSetting = CreateOverriddenSetting(settingDescriptor, objectType, objectId, forcedValue, isReadOnly: true);
            }
            else
            {
                // Otherwise load from DB (if present)
                objectSetting = GetRegularSetting(name, dbStoredSettings, objectType, objectId);
            }

            // Apply default value override 
            if (_overrideProvider != null &&
                _overrideProvider.TryGetDefaultValue(settingDescriptor, objectType, objectId, out var @default))
            {
                objectSetting.DefaultValue = @default;
            }

            return objectSetting;
        }

        private static ObjectSettingEntry CreateOverriddenSetting(SettingDescriptor descriptor, string objectType, string objectId, object rawValue, bool isReadOnly)
        {
            var entry = new ObjectSettingEntry(descriptor)
            {
                ObjectType = objectType,
                ObjectId = objectId,
                IsReadOnly = isReadOnly
            };

            if (entry.IsDictionary)
            {
                entry.AllowedValues = rawValue as object[] ?? Array.Empty<object>();
            }
            else
            {
                entry.Value = rawValue;
            }

            return entry;
        }

        protected virtual ObjectSettingEntry GetFixedSetting(string name)
        {
            var entry = _fixedSettingsDict[name];
            entry.IsReadOnly = true;

            // Convert the default first, so that a value which cannot be converted falls back to an already-typed
            // default rather than to the raw configured object.
            entry.DefaultValue = ConvertFixedValue(entry.DefaultValue, entry.ValueType, fallback: null, name);
            entry.Value = ConvertFixedValue(entry.Value, entry.ValueType, entry.DefaultValue, name);

            return entry;
        }

        private object ConvertFixedValue(object value, SettingValueType valueType, object fallback, string name)
        {
            if (value == null)
            {
                // Fixed settings have always materialized a missing value as the declared type's empty value
                // rather than null. Preserve that; only the failure path below is new.
                return GetEmptyValue(valueType);
            }

            if (SettingValueConverter.TryConvert(value, valueType, out var converted))
            {
                return converted;
            }

            _logger.LogWarning(
                "Fixed setting '{SettingName}' has a configured value that cannot be converted to its declared type '{DeclaredValueType}'. Falling back to the default value.",
                name, valueType);

            return fallback;
        }

        private static object GetEmptyValue(SettingValueType valueType)
        {
            return valueType switch
            {
                SettingValueType.Boolean => false,
                SettingValueType.DateTime => DateTime.MinValue,
                SettingValueType.Decimal => 0m,
                SettingValueType.Integer or SettingValueType.PositiveInteger => 0,
                _ => string.Empty,
            };
        }
    }
}
