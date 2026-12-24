using System;
using System.Reflection;

namespace VirtoCommerce.Platform.Tests.Security;

// TimeZoneInfo.Local has no setter, so the scope replaces the zone cached by the runtime.
public sealed class LocalTimeZoneScope : IDisposable
{
    public static LocalTimeZoneScope SetTimeZone(TimeSpan utcOffset)
    {
        return new LocalTimeZoneScope(utcOffset);
    }

    private LocalTimeZoneScope(TimeSpan utcOffset)
    {
        var id = $"Test UTC{utcOffset}";
        var zone = TimeZoneInfo.CreateCustomTimeZone(id, utcOffset, id, id);

        var cachedData = typeof(TimeZoneInfo)
            .GetField("s_cachedData", BindingFlags.NonPublic | BindingFlags.Static)
            .GetValue(obj: null);

        cachedData.GetType()
            .GetField("_localTimeZone", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(cachedData, zone);
    }

    public void Dispose()
    {
        TimeZoneInfo.ClearCachedData();
    }
}
