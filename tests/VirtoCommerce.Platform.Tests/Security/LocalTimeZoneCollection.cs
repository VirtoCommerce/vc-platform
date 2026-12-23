using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

// Members replace TimeZoneInfo.Local for the whole process through LocalTimeZoneScope.
[CollectionDefinition(Name, DisableParallelization = true)]
public class LocalTimeZoneCollection
{
    public const string Name = "LocalTimeZone";
}
