using System;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.PushNotifications;
using VirtoCommerce.Platform.Core.Settings;
using VirtoCommerce.Platform.Core.Swagger;
using VirtoCommerce.Platform.Web.Infrastructure;
using VirtoCommerce.Platform.Web.Licensing;
using VirtoCommerce.Platform.Web.Model.Home;
using static VirtoCommerce.Platform.Core.PlatformConstants.Settings;

namespace VirtoCommerce.Platform.Web.Controllers
{
    public class HomeController : Controller
    {
        private readonly PlatformOptions _platformOptions;
        private readonly PushNotificationOptions _pushNotificationOptions;
        private readonly WebAnalyticsOptions _webAnalyticsOptions;
        private readonly LocalStorageModuleCatalogOptions _localStorageModuleCatalogOptions;
        private readonly LicenseProvider _licenseProvider;
        private readonly PlatformUIOptions _platformUIOptions;
        private readonly SwaggerPlatformOptions _swaggerPlatformOptions;
        private readonly ISettingsManager _settingsManager;

        public HomeController(
            IOptions<PlatformOptions> platformOptions,
            IOptions<WebAnalyticsOptions> webAnalyticsOptions,
            IOptions<LocalStorageModuleCatalogOptions> localStorageModuleCatalogOptions,
            IOptions<PushNotificationOptions> pushNotificationOptions,
            IOptionsMonitor<PlatformUIOptions> platformUIOptions,
            IOptions<SwaggerPlatformOptions> swaggerPlatformOptions,
            LicenseProvider licenseProvider,
            ISettingsManager settingsManager)
        {
            _platformOptions = platformOptions.Value;
            _webAnalyticsOptions = webAnalyticsOptions.Value;
            _localStorageModuleCatalogOptions = localStorageModuleCatalogOptions.Value;
            _pushNotificationOptions = pushNotificationOptions.Value;
            // The current value, as the admin UI access policy reads it: a controller instance serves one request
            _platformUIOptions = platformUIOptions.CurrentValue;
            _swaggerPlatformOptions = swaggerPlatformOptions.Value;
            _licenseProvider = licenseProvider;
            _settingsManager = settingsManager;
        }

        public async Task<ActionResult> Index()
        {
            if (!_platformUIOptions.Enable)
            {
                // Escape for a URL first (a '#', '?' or '%' in the path base would otherwise cut the link), then for HTML.
                var pathBase = WebUtility.HtmlEncode(Request.PathBase.ToUriComponent());

                return Content(BuildAdminUITurnedOffPage(pathBase, _swaggerPlatformOptions.Enable), "text/html; charset=utf-8");
            }

            var envBannerOptions = _platformUIOptions.EnvironmentBanner ?? new EnvironmentBannerOptions();

            var model = new IndexModel
            {
                PlatformVersion = new HtmlString(Core.Common.PlatformVersion.CurrentVersion.ToString()),
                DemoCredentials = new HtmlString(_platformOptions.DemoCredentials ?? "''"),
                DemoResetTime = new HtmlString(_platformOptions.DemoResetTime ?? "''"),
                WebAnalyticsOptions = _webAnalyticsOptions,
                RefreshProbingFolder = _localStorageModuleCatalogOptions.RefreshProbingFolderOnStart,
                ForceWebSockets = _pushNotificationOptions.ForceWebSockets,
                ShowEnvironmentBanner = envBannerOptions.Enable,
                EnvironmentName = new HtmlString(envBannerOptions.Name),
                EnvironmentTheme = new HtmlString(envBannerOptions.ThemePreset)
            };

            var license = _licenseProvider.GetLicense();

            if (license != null)
            {
                model.SendDiagnosticData = license.ExpirationDate < DateTime.UtcNow || await _settingsManager.GetValueAsync<bool>(Setup.SendDiagnosticData);
                model.License = new HtmlString(JsonConvert.SerializeObject(license, new JsonSerializerSettings
                {
                    ContractResolver = new CamelCasePropertyNamesContractResolver(),
                    DateTimeZoneHandling = DateTimeZoneHandling.Utc
                }).Replace("\"", "'"));
            }

            if (!string.IsNullOrEmpty(model.DemoResetTime.Value) &&
                TimeSpan.TryParse(model.DemoResetTime.Value, out var timeSpan))
            {
                var now = DateTime.UtcNow;
                var resetTime = new DateTime(now.Year, now.Month, now.Day, timeSpan.Hours, timeSpan.Minutes, timeSpan.Seconds, DateTimeKind.Utc);

                if (resetTime < now)
                {
                    resetTime = resetTime.AddDays(1);
                }

                model.DemoResetTime = new HtmlString(JsonConvert.SerializeObject(resetTime).Replace("\"", "'"));
            }

            return View(model);
        }

        public ActionResult Error()
        {
            return View(new ErrorModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }

        private static string BuildAdminUITurnedOffPage(string pathBase, bool showApiDocumentationLink)
        {
            var docsLink = showApiDocumentationLink ? $"<li><a href=\"{pathBase}/docs\">API documentation</a></li>" : string.Empty;

            return $$"""
                <!DOCTYPE html>
                <html lang="en">
                <head>
                    <meta charset="utf-8" />
                    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
                    <title>Virto Commerce Platform</title>
                    <style>
                        body { font-family: system-ui, sans-serif; margin: 2rem; color: #262626; }
                    </style>
                </head>
                <body>
                    <h1>Virto Commerce Platform</h1>
                    <p>The platform is running. The admin UI is turned off on this instance.</p>
                    <ul>
                        {{docsLink}}
                        <li><a href="{{pathBase}}/health">Health</a></li>
                    </ul>
                </body>
                </html>
                """;
        }
    }
}
