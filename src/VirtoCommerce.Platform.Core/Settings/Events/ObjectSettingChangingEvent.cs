using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Events;

namespace VirtoCommerce.Platform.Core.Settings.Events
{
    /// <summary>
    /// Published before changed settings are written to the database. A handler that throws refuses the whole save: nothing is written.
    /// Throw a <see cref="Exceptions.PlatformException"/> with a message for the administrator: the settings API returns it with status 400.
    /// Also published by <see cref="ISettingsManager.CheckObjectSettingsAsync"/>, when nothing is saved, so a handler must only check and change nothing.
    /// Do not refuse the removal of an object's settings: when the object itself is deleted, its settings are removed after it is gone.
    /// </summary>
    public class ObjectSettingChangingEvent : GenericChangedEntryEvent<ObjectSettingEntry>
    {
        public ObjectSettingChangingEvent(IEnumerable<GenericChangedEntry<ObjectSettingEntry>> changedEntries) : base(changedEntries)
        {
        }
    }
}
