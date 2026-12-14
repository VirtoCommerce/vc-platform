using VirtoCommerce.Platform.Core.Security;

namespace VirtoCommerce.Platform.Core
{
    public class PlatformUIOptions
    {
        /// <summary>
        /// False turns the admin UI off: the site root shows the platform's own page, and the files of the admin UI and of what
        /// modules add to it answer 404. Apps (/apps/{appId}/), the API and other files of modules stay available.
        /// </summary>
        public bool Enable { get; set; } = true;

        public EnvironmentBannerOptions EnvironmentBanner { get; set; } = new EnvironmentBannerOptions();

        /// <summary>
        /// Controls which authenticated users may enter the admin UI.
        /// </summary>
        public AdminUIAccessOptions Access { get; set; } = new AdminUIAccessOptions();
    }
}
