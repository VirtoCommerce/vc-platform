using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;

namespace VirtoCommerce.Platform.Web.Controllers.Api
{
    [Produces("application/json")]
    [Route("api/platform/common")]
    [ApiExplorerSettings(IgnoreApi = true)]
    public class CommonController : Controller
    {
        private readonly ICountriesService _countriesService;
        private readonly LoginPageUIOptions _loginPageOptions;
        private readonly PlatformUIOptions _platformUIOptions;
        private readonly IAdminUIContextProvider _adminUIContextProvider;

        public CommonController(ICountriesService countriesService,
            IOptions<LoginPageUIOptions> loginPageOptions,
            IOptionsMonitor<PlatformUIOptions> platformUIOptions,
            IAdminUIContextProvider adminUIContextProvider)
        {
            _countriesService = countriesService;
            _loginPageOptions = loginPageOptions.Value;
            // The current value, as the admin UI routing reads it: a controller instance serves one request
            _platformUIOptions = platformUIOptions.CurrentValue;
            _adminUIContextProvider = adminUIContextProvider;
        }


        [HttpGet]
        [Route("countries")]
        [AllowAnonymous]
        public async Task<ActionResult<List<Country>>> GetCountries()
        {
            var results = await _countriesService.GetCountriesAsync();
            return Ok(results);
        }

        [HttpGet("countries/{countryCode}/regions")]
        public async Task<ActionResult<CountryRegion[]>> GetCountryRegionsAsync(string countryCode)
        {
            var results = await _countriesService.GetCountryRegionsAsync(countryCode);
            return Ok(results);
        }

        /// <summary>
        /// Get the server-side values an admin UI needs before sign-in: platform version, license,
        /// environment banner, whether modules can be installed, and so on.
        /// The admin UI itself is delivered by a module; this endpoint lets any admin UI host read them.
        /// </summary>
        [HttpGet]
        [AllowAnonymous]
        [Route("ui/context")]
        public async Task<ActionResult<AdminUIContext>> GetAdminUIContext()
        {
            if (!_platformUIOptions.Enable)
            {
                return NotFound();
            }

            return Ok(await _adminUIContextProvider.GetContextAsync(HttpContext.RequestAborted));
        }

        /// <summary>
        /// Get predefined login page background options
        /// </summary>
        [HttpGet]
        [AllowAnonymous]
        [Route("ui/loginPageOptions")]
        public ActionResult GetLoginPageUIOptions()
        {
            // options priority - first BackgroundUrl/PatternUrl then presets
            var backgroundUrl = _loginPageOptions.BackgroundUrl;
            var patternUrl = _loginPageOptions.PatternUrl;

            if (string.IsNullOrWhiteSpace(backgroundUrl) &&
                string.IsNullOrWhiteSpace(patternUrl) &&
                !string.IsNullOrWhiteSpace(_loginPageOptions.Preset))
            {
                var preset = _loginPageOptions.Presets?.FirstOrDefault(x => x.Name.EqualsIgnoreCase(_loginPageOptions.Preset));
                backgroundUrl = preset?.BackgroundUrl;
                patternUrl = preset?.PatternUrl;
            }

            return Ok(new
            {
                BackgroundUrl = backgroundUrl,
                PatternUrl = patternUrl,
                ShowForgotPasswordLink = _loginPageOptions.ShowForgotPasswordLink,
            });
        }
    }
}
