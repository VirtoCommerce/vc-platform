using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Core.Settings
{
    public class ObjectSettingEntry : SettingDescriptor
    {
        public ObjectSettingEntry()
        {
        }
        public ObjectSettingEntry(SettingDescriptor descriptor)
        {
            RestartRequired = descriptor.RestartRequired;
            ModuleId = descriptor.ModuleId;
            GroupName = descriptor.GroupName;
            Name = descriptor.Name;
            DisplayName = descriptor.DisplayName;
            IsRequired = descriptor.IsRequired;
            ValueType = descriptor.ValueType;
            AllowedValues = descriptor.AllowedValues;
            DefaultValue = descriptor.DefaultValue;
            IsDictionary = descriptor.IsDictionary;
            IsLocalizable = descriptor.IsLocalizable;
            IsHidden = descriptor.IsHidden;
            IsPublic = descriptor.IsPublic;
        }
        public bool ItHasValues => Value != null || (IsDictionary ? AllowedValues != null : !AllowedValues.IsNullOrEmpty());
        /// <summary>
        /// Setting may belong to any object in system
        /// </summary>
        public string ObjectId { get; set; }
        public string ObjectType { get; set; }
        /// <summary>
        /// Flag indicates the this setting is read only and can't be changed
        /// </summary>
        public bool IsReadOnly { get; set; }

        public object Value { get; set; }

        /// <summary>
        /// A short keyed fingerprint of the value of a <see cref="SettingValueType.SecureString"/> setting.
        /// API responses fill it in place of the value, so a reader can tell whether two values differ without seeing them.
        /// It is not filled in memory and is ignored on save.
        /// </summary>
        public string ValueFingerprint { get; set; }

        protected override IEnumerable<object> GetEqualityComponents()
        {
            yield return Name;
            yield return ObjectId;
            yield return ObjectType;
        }
    }
}
