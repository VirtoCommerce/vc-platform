namespace VirtoCommerce.Platform.Core.Swagger
{
    public class SwaggerPlatformOptions
    {
        /// <summary>
        /// Enable (default) or disable swagger at the startup (switch off endpoints for swagger UI and docs)
        /// </summary>
        public bool Enable { get; set; } = true;

        /// <summary>
        /// Require the default authorization policy and the platform:developer-tools:access permission for swagger UI and docs (disabled by default)
        /// </summary>
        public bool RequireAuthorization { get; set; }
    }
}
