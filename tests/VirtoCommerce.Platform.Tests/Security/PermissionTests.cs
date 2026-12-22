using VirtoCommerce.Platform.Core.Security;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Security;

public class PermissionTests
{
    [Theory]
    [InlineData("test:read", false, "test:read")]
    [InlineData("test:read|[{\"Scope\":\"test-scope\"}]", true, "test:read")]
    [InlineData("test:write|[{\"Scope\":\"test-scope\"}]", true, "test:write")]
    public void IsScoped_ReturnsPermissionName(string claimValue, bool expectedIsScoped, string expectedPermissionName)
    {
        // Arrange

        // Act
        var isScoped = Permission.IsScoped(claimValue, out var permissionName);

        // Assert
        Assert.Equal(expectedIsScoped, isScoped);
        Assert.Equal(expectedPermissionName, permissionName.ToString());
    }
}
