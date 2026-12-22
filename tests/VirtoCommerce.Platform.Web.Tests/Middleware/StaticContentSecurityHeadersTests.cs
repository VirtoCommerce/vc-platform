using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Moq;
using VirtoCommerce.Platform.Web.Middleware;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Middleware;

public class StaticContentSecurityHeadersTests
{
    [Theory]
    [InlineData("/cms-content/Pages/B2B-store/page.html")]
    [InlineData("/cms-content/Themes/B2B-store/default/templates/index.liquid")]
    [InlineData("/assets/catalog/logo.svg")]
    [InlineData("/CMS-Content/upload.html")]
    [InlineData("//cms-content/upload.html")]
    [InlineData("/\\cms-content/upload.html")]
    [InlineData("/cms-content//upload.html")]
    public void OnPrepareResponse_UploadedContent_IsSandboxed(string path)
    {
        var context = Prepare(new StaticContentSecurityHeaders(null), path);

        Assert.Equal("nosniff", context.Response.Headers.XContentTypeOptions);
        Assert.Equal("sandbox", context.Response.Headers.ContentSecurityPolicy);
        // the platform's security headers policy adds the sandbox directive for this request
        Assert.True(context.Items.ContainsKey("Security-Headers-Sandbox"));
    }

    [Theory]
    [InlineData("/css/platform.css")]
    [InlineData("/js/app.js")]
    [InlineData("/assets-other/file.html")]
    [InlineData("/cms-contentx/file.html")]
    public void OnPrepareResponse_OtherStaticFiles_AreUnchanged(string path)
    {
        var context = Prepare(new StaticContentSecurityHeaders(null), path);

        Assert.False(context.Response.Headers.ContainsKey("X-Content-Type-Options"));
        Assert.False(context.Response.Headers.ContainsKey("Content-Security-Policy"));
        Assert.False(context.Items.ContainsKey("Security-Headers-Sandbox"));
    }

    [Fact]
    public void OnPrepareResponse_ConfiguredPaths_ReplaceTheDefaults()
    {
        var headers = new StaticContentSecurityHeaders(["files/", "/uploads"]);

        Assert.Equal("sandbox", Prepare(headers, "/files/a.html").Response.Headers.ContentSecurityPolicy);
        Assert.Equal("sandbox", Prepare(headers, "/uploads/a.svg").Response.Headers.ContentSecurityPolicy);
        Assert.False(Prepare(headers, "/cms-content/a.html").Response.Headers.ContainsKey("Content-Security-Policy"));
    }

    [Fact]
    public void OnPrepareResponse_EmptyPaths_TurnItOff()
    {
        var context = Prepare(new StaticContentSecurityHeaders([]), "/cms-content/a.html");

        Assert.False(context.Response.Headers.ContainsKey("Content-Security-Policy"));
    }

    private static DefaultHttpContext Prepare(StaticContentSecurityHeaders headers, string path)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = path;

        headers.OnPrepareResponse(new StaticFileResponseContext(httpContext, Mock.Of<IFileInfo>()));

        return httpContext;
    }
}
