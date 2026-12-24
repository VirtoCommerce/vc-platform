using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Json;
using VirtoCommerce.Platform.Core.JsonConverters;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Web.Json;

/// <summary>
/// Gives the API response settings their own contract resolver, which masks secret setting values.
/// The MVC JSON options keep theirs, so request bodies and the export and import serializer see real values.
/// </summary>
public class SecureSettingsOutputConfiguration : IPostConfigureOptions<OutputJsonSerializerSettings>
{
    private readonly ISecureSettingFingerprintProvider _fingerprintProvider;
    private readonly ILogger<SecureSettingsOutputConfiguration> _logger;

    public SecureSettingsOutputConfiguration(ISecureSettingFingerprintProvider fingerprintProvider, ILogger<SecureSettingsOutputConfiguration> logger)
    {
        _fingerprintProvider = fingerprintProvider;
        _logger = logger;
    }

    public void PostConfigure(string name, OutputJsonSerializerSettings options)
    {
        if (options.ContractResolver is SecureSettingsContractResolver)
        {
            return;
        }

        if (options.ContractResolver is null || options.ContractResolver.GetType() == typeof(PolymorphJsonContractResolver))
        {
            options.ContractResolver = new SecureSettingsContractResolver(_fingerprintProvider);
            return;
        }

        _logger.LogWarning("API responses use the custom contract resolver {ContractResolver}; secret setting values are not masked in them.",
            options.ContractResolver.GetType().FullName);
    }
}
