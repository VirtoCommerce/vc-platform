using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Core
{
    public class PlatformUIOptions
    {
        /// <summary>
        /// False marks an instance that answers machines only: the site root and the root of every app (/apps/{appId}/) show
        /// the platform's own page, and the files of a UI answer 404. The API and other files of modules stay available.
        /// </summary>
        public bool Enable { get; set; } = true;

        public EnvironmentBannerOptions EnvironmentBanner { get; set; } = new EnvironmentBannerOptions();

        /// <summary>
        /// Controls which authenticated users may enter the admin UI.
        /// </summary>
        public AdminUIAccessOptions Access { get; set; } = new AdminUIAccessOptions();
    }
}
