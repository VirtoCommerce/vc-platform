using System;
using System.Linq;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Web.Security;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Security;

/// <summary>
/// A sign-in permission without its account type scope could only be granted for every account type.
/// </summary>
public class PlatformPermissionScopesTests
{
    [Theory]
    [InlineData(PlatformConstants.Security.Permissions.SecurityUpdateSignInMethods)]
    [InlineData(PlatformConstants.Security.Permissions.SecurityUpdateSignInKeys)]
    [InlineData(PlatformConstants.Security.Permissions.SecurityUpdateCredentials)]
    public void UsePlatformPermissions_SignInPermission_CanBeLimitedToAccountTypes(string permissionName)
    {
        var registrar = new DefaultPermissionProvider();
        var services = new ServiceCollection().AddSingleton<IPermissionsRegistrar>(registrar).BuildServiceProvider();
        var appBuilder = new Mock<IApplicationBuilder>();
        appBuilder.SetupGet(x => x.ApplicationServices).Returns(services);

        appBuilder.Object.UsePlatformPermissions();

        registrar.GetAllPermissions().Single(x => x.Name == permissionName)
            .AvailableScopes.Should().ContainSingle(x => x is AccountTypeScope);
    }
}
