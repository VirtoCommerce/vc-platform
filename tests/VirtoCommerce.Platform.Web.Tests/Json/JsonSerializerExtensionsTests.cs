using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.JsonConverters;
using VirtoCommerce.Platform.Web.Json;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Json;

[Trait("Category", "Unit")]
public class JsonSerializerExtensionsTests
{
    [Fact]
    public void AddMissingConverters_SerializerCreatedBeforePolymorphConverter_CreatesDerivedType()
    {
        // Arrange
        AbstractTypeFactory<Animal>.OverrideType<Animal, Dog>();
        var settings = new JsonSerializerSettings();
        var serializer = JsonSerializer.Create(settings);
        settings.Converters.Add(new PolymorphJsonConverter());

        // Act
        serializer.AddMissingConverters(settings);

        // Assert
        using var reader = new JsonTextReader(new StringReader("""{"Breed":"Collie"}"""));
        var dog = Assert.IsType<Dog>(serializer.Deserialize<Animal>(reader));
        Assert.Equal("Collie", dog.Breed);
    }

    [Fact]
    public void AddMissingConverters_SomeConvertersAlreadyAdded_KeepsOrderWithoutDuplicates()
    {
        // Arrange
        var settings = new JsonSerializerSettings { Converters = [new StringEnumConverter(), new VersionConverter()] };
        var serializer = JsonSerializer.Create(settings);
        settings.Converters.Add(new IsoDateTimeConverter());
        settings.Converters.Add(new PolymorphJsonConverter());

        // Act
        serializer.AddMissingConverters(settings);

        // Assert
        Assert.Equal(settings.Converters, serializer.Converters);
    }

    private class Animal
    {
    }

    private sealed class Dog : Animal
    {
        public string Breed { get; set; }
    }
}
