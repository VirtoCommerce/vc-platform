using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Core
{
    public class PlatformUIOptions
    {
        /// <summary>
        /// False turns the admin UI off: the site root and the root of every app that declares an admin UI (AngularJS
        /// admin, Admin Shell: /apps/{appId}/) show the platform's own page instead of any admin UI, and the files of an
        /// admin UI app the platform serves answer 404 (under /apps/{appId}/ for an app-hosted one, and under
        /// /modules/$(ModuleId)/ for any). Apps without an admin UI declaration are not affected. The API is not
        /// affected, under any of its addresses.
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
