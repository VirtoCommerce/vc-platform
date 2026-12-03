namespace VirtoCommerce.Platform.Web.Security;

public class SecurityHeadersOptions
{
    /// <summary>
    /// Allows to configure X-Frame-Options header.
    /// Allowed values: Deny - default, SameOrigin, or custom uri.
    /// </summary>
    public string FrameOptions { get; set; } = "Deny";

    /// <summary>
    /// Allows to configure values for FrameAncestors in Content-Security-Header header.
    /// Allowed values: None - default, Self, or custom uri.
    /// </summary>
    public string FrameAncestors { get; set; } = "None";

    /// <summary>
    /// Allows to configure Cross-Origin-Resource-Policy header of static files: the web root and the files of modules.
    /// Other responses always get same-site.
    /// Allowed values: SameSite - default, SameOrigin, CrossOrigin, or the header's own same-site, same-origin, cross-origin.
    /// Any other value works as the default.
    /// </summary>
    public string StaticFilesResourcePolicy { get; set; } = "SameSite";
}
