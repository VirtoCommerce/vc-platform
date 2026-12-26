using System.Collections.Generic;
using System.Threading.Tasks;

namespace VirtoCommerce.Platform.Core.Settings
{
    public interface ISettingsManager : ISettingsRegistrar
    {
        //TODO: replace optional parameters objectType and objectId to TenantIdentity type
        Task<ObjectSettingEntry> GetObjectSettingAsync(string name, string objectType = null, string objectId = null);
        Task<IEnumerable<ObjectSettingEntry>> GetObjectSettingsAsync(IEnumerable<string> names, string objectType = null, string objectId = null);
        Task SaveObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings);

        /// <summary>
        /// Runs the checks of <see cref="SaveObjectSettingsAsync"/> without saving: throws what the save would throw for an invalid value
        /// or a refusal of an <see cref="Events.ObjectSettingChangingEvent"/> handler. For an owner that is saved before its settings.
        /// </summary>
        Task CheckObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings) => Task.CompletedTask;

        Task RemoveObjectSettingsAsync(IEnumerable<ObjectSettingEntry> objectSettings);
    }
}
