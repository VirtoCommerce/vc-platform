using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Exceptions;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Web.Controllers.Api
{
    [Produces("application/json")]
    [Route("api/platform/settings")]
    [Authorize]
    public class SettingController : Controller
    {
        private readonly ISettingsManager _settingsManager;
        private readonly ISettingsSearchService _settingsSearchService;

        public SettingController(ISettingsManager settingsManager, ISettingsSearchService settingsSearchService)
        {
            _settingsManager = settingsManager;
            _settingsSearchService = settingsSearchService;
        }

        /// <summary>
        /// Get all settings
        /// </summary>
        /// <returns></returns>
        [HttpGet]
        [Route("")]
        [Authorize(PlatformConstants.Security.Permissions.SettingQuery)]
        public Task<ActionResult<ObjectSettingEntry[]>> GetAllGlobalSettings()
        {
            return GetGlobalModuleSettingsAsync(id: null);
        }

        /// <summary>
        /// Get settings registered by specific module
        /// </summary>
        /// <param name="id">Module ID.</param>
        /// <returns></returns>
        [HttpGet]
        [Route("modules/{id}")]
        [Authorize(PlatformConstants.Security.Permissions.SettingQuery)]
        public async Task<ActionResult<ObjectSettingEntry[]>> GetGlobalModuleSettingsAsync(string id)
        {
            var criteria = AbstractTypeFactory<SettingsSearchCriteria>.TryCreateInstance();
            criteria.ModuleId = id;
            criteria.IsHidden = false;

            var result = await _settingsSearchService.SearchAllNoCloneAsync(criteria);
            return Ok(result);
        }

        /// <summary>
        /// Get setting details by name
        /// </summary>
        /// <param name="name">Setting system name.</param>
        /// <returns></returns>
        [HttpGet]
        [Route("{name}")]
        [Authorize(PlatformConstants.Security.Permissions.SettingQuery)]
        public async Task<ActionResult<ObjectSettingEntry>> GetGlobalSettingAsync(string name)
        {
            var result = await _settingsManager.GetObjectSettingAsync(name);
            return Ok(result);
        }

        /// <summary>
        /// Update settings values
        /// </summary>
        /// <param name="objectSettings"></param>
        [HttpPost]
        [Route("")]
        [Authorize(PlatformConstants.Security.Permissions.SettingUpdate)]
        [ProducesResponseType(typeof(void), StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<ActionResult> UpdateAsync([FromBody] ObjectSettingEntry[] objectSettings)
        {
            using (await AsyncLock.GetLockByKey("settings").LockAsync())
            {
                try
                {
                    await _settingsManager.SaveObjectSettingsAsync(objectSettings);
                }
                catch (PlatformException ex)
                {
                    // An invalid value or a refusal of an ObjectSettingChangingEvent handler: the administrator can fix it, it is not a server error
                    return BadRequest(new { message = ex.Message });
                }
            }
            return NoContent();
        }

        /// <summary>
        /// Get array setting values by name
        /// </summary>
        /// <param name="name">Setting system name.</param>
        /// <returns></returns>
        [HttpGet]
        [Route("values/{name}")]
        [ApiExplorerSettings(IgnoreApi = true)]
        public async Task<ActionResult<object[]>> GetArrayAsync(string name)
        {
            var setting = await _settingsManager.GetObjectSettingAsync(name);

            // This endpoint feeds value lists for any back-office user; a secure value needs the settings read permission
            if (setting?.ValueType == SettingValueType.SecureString && !await CanQuerySettingsAsync())
            {
                return Forbid();
            }

            return Ok(GetValues(setting));
        }

        private static object[] GetValues(ObjectSettingEntry setting)
        {
            object[] result = null;
            if (setting != null)
            {
                if (!setting.AllowedValues.IsNullOrEmpty())
                {
                    result = setting.AllowedValues;
                }
                else if (setting.Value != null)
                {
                    result = new[] { setting.Value };
                }
                else if (setting.DefaultValue != null)
                {
                    result = new[] { setting.DefaultValue };
                }
            }

            // the response holds bare values, which the API response settings cannot recognize as secret;
            // an empty value stays empty, as in every other settings response
            if (result != null && SecureSettingValues.IsSecure(setting))
            {
                result = result.Select(x => SecureSettingValues.HasValue(x) ? SecureSettingValues.Mask : x).ToArray();
            }

            return result;
        }

        private async Task<bool> CanQuerySettingsAsync()
        {
            var authorizationService = HttpContext.RequestServices.GetRequiredService<IAuthorizationService>();
            var authorizationResult = await authorizationService.AuthorizeAsync(User, PlatformConstants.Security.Permissions.SettingQuery);

            return authorizationResult.Succeeded;
        }

        /// <summary>
        /// Get UI customization setting
        /// </summary>
        /// <returns></returns>
        [HttpGet]
        [AllowAnonymous]
        [Route("ui/customization")]
        public async Task<ActionResult<ObjectSettingEntry>> GetUICustomizationSetting()
        {
            var result = await _settingsManager.GetObjectSettingAsync(PlatformConstants.Settings.UserInterface.Customization.Name);
            return Ok(result);
        }
    }
}
