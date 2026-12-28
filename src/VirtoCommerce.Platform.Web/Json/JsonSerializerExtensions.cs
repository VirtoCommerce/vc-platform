using System.Linq;
using Newtonsoft.Json;

namespace VirtoCommerce.Platform.Web.Json;

public static class JsonSerializerExtensions
{
    public static void AddMissingConverters(this JsonSerializer serializer, JsonSerializerSettings settings)
    {
        foreach (var converter in settings.Converters.Except(serializer.Converters))
        {
            serializer.Converters.Add(converter);
        }
    }
}
