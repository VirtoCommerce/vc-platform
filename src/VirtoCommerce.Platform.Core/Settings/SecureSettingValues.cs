using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtoCommerce.Platform.Core.Settings
{
    /// <summary>
    /// The placeholder that API responses carry instead of the value of a <see cref="SettingValueType.SecureString"/> setting.
    /// A setting saved with this placeholder as its value keeps the value already stored.
    /// </summary>
    public static class SecureSettingValues
    {
        public const string Mask = "********";

        public static bool IsMask(object value)
        {
            return value is string text && text == Mask;
        }

        public static bool IsSecure(SettingDescriptor descriptor)
        {
            return descriptor?.ValueType == SettingValueType.SecureString;
        }

        /// <summary>
        /// Replaces, in a { name: value } dictionary, every value of a <see cref="SettingValueType.SecureString"/> setting with <see cref="Mask"/>.
        /// Empty values stay as they are, so a reader can still see that a value is not set.
        /// </summary>
        public static void MaskValues(IDictionary<string, object> values, IEnumerable<SettingDescriptor> descriptors)
        {
            ArgumentNullException.ThrowIfNull(values);
            ArgumentNullException.ThrowIfNull(descriptors);

            var secureNames = descriptors
                .Where(IsSecure)
                .Select(x => x.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var name in values.Keys.Where(secureNames.Contains).ToList())
            {
                if (HasValue(values[name]))
                {
                    values[name] = Mask;
                }
            }
        }

        public static bool HasValue(object value)
        {
            return value != null && !(value is string text && text.Length == 0);
        }
    }
}
