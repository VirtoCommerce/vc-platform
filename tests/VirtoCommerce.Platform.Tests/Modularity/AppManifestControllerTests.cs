using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using VirtoCommerce.Platform.Core.JsonConverters;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Security.Authorization;
using VirtoCommerce.Platform.Web.Controllers.Api;
using VirtoCommerce.Platform.Web.Model.Modularity;
using Xunit;

namespace VirtoCommerce.Platform.Tests.Modularity;

public class AppManifestControllerTests
{
    [Fact]
    public async Task GetManifest_WritesContributionsAsTheObjectTheyAre_NotAsAString()
    {
        var controller = NewController(new PluginDescriptor
        {
            Id = "sales-rep",
            Contributions = """{"format":1,"anything":{"nested":true}}""",
        });

        var json = Serialize(await controller.GetManifest("vc-frontend"));

        var contributions = json["plugins"]![0]!["contributions"];
        Assert.Equal(JTokenType.Object, contributions!.Type);
        Assert.Equal(1, contributions["format"]!.Value<int>());
        Assert.True(contributions["anything"]!["nested"]!.Value<bool>());
    }

    [Fact]
    public async Task GetManifest_OmitsContributions_WhenThePluginDeclaresNone()
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep" });

        var json = Serialize(await controller.GetManifest("vc-frontend"));

        Assert.Null(json["plugins"]![0]!["contributions"]);
    }

    [Fact]
    public async Task GetManifest_Anonymous_ReturnsEmptyVersions()
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep", Version = "3.1010.0" }, caller: Caller.Anonymous);

        var json = Serialize(await controller.GetManifest("vc-frontend"));

        Assert.Equal(string.Empty, json["version"]!.Value<string>());
        Assert.Equal(string.Empty, json["plugins"]![0]!["version"]!.Value<string>());
        Assert.Equal("sales-rep", json["plugins"]![0]!["id"]!.Value<string>());
    }

    [Fact]
    public async Task GetManifest_Customer_ReturnsEmptyVersions()
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep", Version = "3.1010.0" }, caller: Caller.Customer);

        var json = Serialize(await controller.GetManifest("vc-frontend"));

        Assert.Equal(string.Empty, json["plugins"]![0]!["version"]!.Value<string>());
    }

    [Fact]
    public async Task GetManifest_BackOfficeUser_ReturnsVersions()
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep", Version = "3.1010.0" }, caller: Caller.BackOffice);

        var json = Serialize(await controller.GetManifest("vc-frontend"));

        Assert.Equal("3.1113.0", json["version"]!.Value<string>());
        Assert.Equal("3.1010.0", json["plugins"]![0]!["version"]!.Value<string>());
    }

    [Fact]
    public async Task GetManifest_AnonymousAndBackOffice_GetDifferentETags()
    {
        var plugin = new PluginDescriptor { Id = "sales-rep", Version = "3.1010.0" };
        var anonymous = NewController(plugin, caller: Caller.Anonymous);
        var backOffice = NewController(plugin, caller: Caller.BackOffice);

        await anonymous.GetManifest("vc-frontend");
        await backOffice.GetManifest("vc-frontend");

        Assert.NotEqual(
            anonymous.Response.Headers.ETag.ToString(),
            backOffice.Response.Headers.ETag.ToString());
    }

    [Theory]
    [InlineData(Caller.Anonymous, false, typeof(UnauthorizedResult))]
    [InlineData(Caller.Customer, false, typeof(ForbidResult))]
    [InlineData(Caller.BackOffice, false, typeof(ForbidResult))]
    [InlineData(Caller.BackOffice, true, typeof(OkObjectResult))]
    public async Task GetManifest_AppWithPermission_RequiresIt(Caller caller, bool hasPermission, System.Type expectedResult)
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep" }, caller, appPermission: "sales-rep:access", hasPermission: hasPermission);

        var result = await controller.GetManifest("vc-frontend");

        Assert.IsType(expectedResult, result.Result);
    }

    [Fact]
    public async Task GetManifest_AppWithoutPermission_IsOpenToAnonymous()
    {
        var controller = NewController(new PluginDescriptor { Id = "sales-rep" }, caller: Caller.Anonymous);

        var result = await controller.GetManifest("vc-frontend");

        Assert.IsType<OkObjectResult>(result.Result);
    }

    public enum Caller
    {
        Anonymous,
        Customer,
        BackOffice,
    }

    private static AppManifestController NewController(PluginDescriptor plugin, Caller caller = Caller.BackOffice, string appPermission = null, bool hasPermission = false)
    {
        var service = new Mock<IAppManifestService>();
        service.Setup(s => s.GetManifest("vc-frontend")).Returns(new AppManifestDescriptor
        {
            AppId = "vc-frontend",
            Version = "3.1113.0",
            AppPermission = appPermission,
            Hash = "ABC",
            Plugins = [plugin],
        });

        var hostEnvironment = new Mock<IHostEnvironment>();
        hostEnvironment.SetupGet(x => x.EnvironmentName).Returns(Environments.Production);

        var defaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        var policyProvider = new Mock<IAuthorizationPolicyProvider>();
        policyProvider.Setup(x => x.GetDefaultPolicyAsync()).ReturnsAsync(defaultPolicy);

        var authorizationService = new Mock<IAuthorizationService>();
        authorizationService
            .Setup(x => x.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object>(), It.IsAny<IEnumerable<IAuthorizationRequirement>>()))
            .ReturnsAsync((ClaimsPrincipal _, object _, IEnumerable<IAuthorizationRequirement> requirements) =>
            {
                var granted = requirements.Any(x => x is PermissionAuthorizationRequirement)
                    ? caller == Caller.BackOffice && hasPermission
                    : caller == Caller.BackOffice;
                return granted ? AuthorizationResult.Success() : AuthorizationResult.Failed();
            });

        var services = new ServiceCollection()
            .AddSingleton(authorizationService.Object)
            .AddSingleton(policyProvider.Object)
            .BuildServiceProvider();

        var user = caller == Caller.Anonymous
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "user")], "test"));

        return new AppManifestController(service.Object, hostEnvironment.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { RequestServices = services, User = user },
            },
        };
    }

    // The parts of Startup's AddNewtonsoftJson settings that shape this response.
    private static readonly JsonSerializerSettings s_mvcSettings = new()
    {
        ContractResolver = new PolymorphJsonContractResolver(),
        NullValueHandling = NullValueHandling.Ignore,
    };

    private static JObject Serialize(ActionResult<AppManifestResponse> result)
    {
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        return JObject.Parse(JsonConvert.SerializeObject(ok.Value, s_mvcSettings));
    }
}
