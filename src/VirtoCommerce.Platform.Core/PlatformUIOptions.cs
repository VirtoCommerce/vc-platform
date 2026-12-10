using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Core
{
    public class PlatformUIOptions
    {
        /// <summary>
        /// False marks an instance that answers machines only, such as the backend of a storefront or of integrations, and
        /// has no interactive user: the site root and the root of every app (/apps/{appId}/) show the platform's own page,
        /// and the files of the admin UI, apps (/apps/{appId}/...) and modules (/modules/$(ModuleId)/...) answer 404. The
        /// plugins modules ship for a storefront stay available, and so does the API.
        /// </summary>
        public bool Enable { get; set; } = true;

        public EnvironmentBannerOptions EnvironmentBanner { get; set; } = new EnvironmentBannerOptions();

        /// <summary>
        /// Controls which authenticated users may enter the admin UI.
        /// </summary>
        public AdminUIAccessOptions Access { get; set; } = new AdminUIAccessOptions();
    }
}
