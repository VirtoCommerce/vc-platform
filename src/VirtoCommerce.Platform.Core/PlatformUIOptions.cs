using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Core
{
    public class PlatformUIOptions
    {
        /// <summary>
        /// False marks an instance that answers machines only, such as the backend of a storefront or of integrations, and
        /// has no interactive user: the site root and the root of every app (/apps/{appId}/) show the platform's own page,
        /// and the files of apps (/apps/{appId}/...) and those of modules that a UI is made of (/modules/$(ModuleId)/dist/...)
        /// answer 404. Other files of modules stay available, and so does the API, under any of its addresses, but for the
        /// admin UI's own GET api/platform/common/ui/context.
        /// </summary>
        public bool Enable { get; set; } = true;

        public EnvironmentBannerOptions EnvironmentBanner { get; set; } = new EnvironmentBannerOptions();

        /// <summary>
        /// Controls which authenticated users may enter the admin UI.
        /// </summary>
        public AdminUIAccessOptions Access { get; set; } = new AdminUIAccessOptions();

        /// <summary>
        /// The <c>&lt;app&gt;</c> id of the admin UI served at the site root. Empty: the installed admin UI with the
        /// highest <c>&lt;adminUI priority&gt;</c>. <c>none</c>: no admin UI at the root, the platform shows its own page.
        /// Any installed app can be named, also one without <c>&lt;adminUI&gt;</c>; it is then served like an
        /// <see cref="Modularity.AdminUIHosting.App"/> admin UI.
        /// </summary>
        public string RootApp { get; set; }
    }
}
