using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NetEscapades.AspNetCore.SecurityHeaders.Headers.ContentSecurityPolicy;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Search;
using VirtoCommerce.Platform.Core.Security.SignInLog;
using VirtoCommerce.Platform.Core.Security.SignInMethods;
using VirtoCommerce.Platform.Security;
using VirtoCommerce.Platform.Security.Exceptions;
using VirtoCommerce.Platform.Security.Handlers;
using VirtoCommerce.Platform.Security.OpenIddict;
using VirtoCommerce.Platform.Security.OpenIddict.ClientRegistration;
using VirtoCommerce.Platform.Security.Repositories;
using VirtoCommerce.Platform.Security.Services;
using VirtoCommerce.Platform.Security.SignInLog;
using VirtoCommerce.Platform.Security.SignInMethods;

namespace VirtoCommerce.Platform.Web.Security
{
    public static class ServiceCollectionExtensions
    {
        private const string _scpFormActionUriKey = "Content-Security-Policy-Form-Action-Uri";
        private const string _denyFramingKey = "Security-Headers-Deny-Framing";
        private const string _staticFilesResourcePolicyKey = "Security-Headers-Static-Files-Resource-Policy";
        private static readonly ConcurrentDictionary<(string FormActionUri, bool DenyFraming, string ResourcePolicy), HeaderPolicyCollection> _policyCache = new();

        // The values of SecurityHeaders:StaticFilesResourcePolicy, in the section's own spelling and in the header's
        private static readonly Dictionary<string, Action<CrossOriginResourcePolicyBuilder>> _resourcePolicies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["SameSite"] = builder => builder.SameSite(),
            ["same-site"] = builder => builder.SameSite(),
            ["SameOrigin"] = builder => builder.SameOrigin(),
            ["same-origin"] = builder => builder.SameOrigin(),
            ["CrossOrigin"] = builder => builder.CrossOrigin(),
            ["cross-origin"] = builder => builder.CrossOrigin(),
        };

        public static IServiceCollection AddSecurityServices(this IServiceCollection services, Action<AuthorizationOptions> setupAction = null)
        {
            services.AddTransient<ISecurityRepository, SecurityRepository>();
            services.AddTransient<Func<ISecurityRepository>>(provider => () => provider.CreateScope().ServiceProvider.GetService<ISecurityRepository>());

            // TryAdd so a project can register its own key format or hash before the platform does.
            services.TryAddSingleton<IApiKeyHasher, Sha256ApiKeyHasher>();
            services.TryAddSingleton<IApiKeyGenerator, DefaultApiKeyGenerator>();
            services.AddSingleton<IUserApiKeyService, UserApiKeyService>();
            services.TryAddSingleton<IUserSecurityChangeAuthorizer, UserSecurityChangeAuthorizer>();
            services.TryAddSingleton<IUserAccountManagementAuthorizer, UserAccountManagementAuthorizer>();
            services.AddSingleton<IUserSignInLogService, UserSignInLogService>();
            services.AddSingleton<IUserSignInLogSearchService, UserSignInLogSearchService>();

            // Buffer sizing is tunable from the "SignInLog" configuration section rather than baked in.
            services.AddOptions<SignInLogOptions>().BindConfiguration("SignInLog");

            // One instance serving both roles: the hosted service drains the same channel the writer fills.
            services.AddSingleton<BufferedUserSignInLogWriter>();
            services.AddSingleton<IUserSignInLogWriter>(provider => provider.GetRequiredService<BufferedUserSignInLogWriter>());
            services.AddHostedService(provider => provider.GetRequiredService<BufferedUserSignInLogWriter>());
            services.AddSingleton<IUserApiKeySearchService, UserApiKeySearchService>();

            services.AddScoped<IUserNameResolver, HttpContextUserResolver>();
            services.AddSingleton<IPermissionsRegistrar, DefaultPermissionProvider>();
            // TryAdd so a module can replace the rules from IPlatformStartup.ConfigureServices too, which runs before this
            services.TryAddSingleton<IOAuthAppRules, OAuthAppRules>();
            services.TryAddSingleton<IOAuthLoginPathProvider, OAuthLoginPathProvider>();
            services.TryAddSingleton<IClientMetadataValidator, ClientMetadataValidator>();
            services.TryAddSingleton<IClientIdMetadataDocumentResolver, ClientIdMetadataDocumentResolver>();
            services.TryAddScoped<ISelfRegisteredClientFactory, SelfRegisteredClientFactory>();
            services.TryAddScoped<IDynamicClientRegistrationService, DynamicClientRegistrationService>();
            services.AddScoped<IRoleSearchService, RoleSearchService>();

            //Register as singleton because this abstraction can be used as dependency in singleton services
            services.AddSingleton<IUserSearchService>(provider =>
            {
                var scope = provider.CreateScope();
                return new UserSearchService(scope.ServiceProvider.GetService<Func<UserManager<ApplicationUser>>>(),
                                             scope.ServiceProvider.GetService<Func<RoleManager<Role>>>());
            });

            //Identity dependencies override
            services.TryAddScoped<RoleManager<Role>, CustomRoleManager>();
            services.TryAddScoped<UserManager<ApplicationUser>, CustomUserManager>();
            services.TryAddScoped<SignInManager<ApplicationUser>, VirtoSignInManager>();
            services.TryAddScoped<IPasswordValidator<ApplicationUser>, CustomPasswordValidator>();
            services.TryAddScoped<IdentityErrorDescriber, CustomIdentityErrorDescriber>();
            services.TryAddScoped<IUserStore<ApplicationUser>, CustomUserStore>();
            services.AddSingleton<Func<RoleManager<Role>>>(provider => () => provider.CreateScope().ServiceProvider.GetService<RoleManager<Role>>());
            services.AddSingleton<Func<UserManager<ApplicationUser>>>(provider => () => provider.CreateScope().ServiceProvider.GetService<UserManager<ApplicationUser>>());
            services.AddSingleton<Func<SignInManager<ApplicationUser>>>(provider => () => provider.CreateScope().ServiceProvider.GetService<SignInManager<ApplicationUser>>());
            //Use custom ClaimsPrincipalFactory to add system roles claims for user principal
            services.TryAddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, CustomUserClaimsPrincipalFactory>();
            services.AddScoped<ITwoFactorSignInService, TwoFactorSignInService>();

            services.AddScoped<ISignInMethodService, SignInMethodService>();
            services.AddScoped<ISignInMethodProvider, PasswordSignInMethodProvider>();
            services.AddScoped<ISignInMethodProvider, ExternalSignInMethodProvider>();

            if (setupAction != null)
            {
                services.Configure(setupAction);
            }

            services.AddSingleton<LogChangesUserChangedEventHandler>();
            services.AddSingleton<LogUserSignInEventHandler>();
            services.AddSingleton<UserApiKeyActualizeEventHandler>();
            services.AddSingleton<RevokeUserTokenEventHandler>();

            services.AddTransient<IServerCertificateService, ServerCertificateService>();

            return services;
        }

        /// <summary>
        /// Save newly generated (if it so) server certificate to the shared storage.
        /// The call of this method should be under distributed lock between platform instances
        /// to synchronize old certs checks
        /// </summary>
        /// <param name="app"></param>
        /// <param name="currentCert"></param>
        /// <exception cref="ServerCertificateReplacedException"></exception>
        public static void UpdateServerCertificateIfNeed(this IApplicationBuilder app, ServerCertificate currentCert)
        {
            var certificateStorage = app.ApplicationServices.GetService<ICertificateLoader>();
            var certificateService = app.ApplicationServices.GetService<IServerCertificateService>();
            var possiblyOldCert = certificateStorage.Load(); // Previously stored cert (possibly old, default or just created by another platform instance)
            if (!possiblyOldCert.SerialNumber.EqualsIgnoreCase(currentCert.SerialNumber))
            {   // Therefore, currentCert is newly generated and needs to be saved.
                // But we should check if old cert is stored
                if (possiblyOldCert.StoredInDb && !possiblyOldCert.Expired)
                {
                    throw new ServerCertificateReplacedException("The other starting up instance of the platform replaced server certificate. Current instance should be restarted to use new server certificate.");
                }

                if (!string.IsNullOrEmpty(possiblyOldCert.Id))
                {
                    // Delete old certificate in case of one exists (the ID of newly generated certs is null)
                    certificateService.DeleteAsync([possiblyOldCert.Id]).GetAwaiter().GetResult();
                }

                certificateService.SaveChangesAsync([currentCert]).GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Configure Forwarded Headers to support custom load balancer
        /// https://docs.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-6.0
        /// </summary>
        /// <param name="services"></param>
        public static void AddForwardedHeaders(this IServiceCollection services)
        {
            // https://docs.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-6.0
            if (Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED").EqualsIgnoreCase("true"))
            {
                services.Configure<ForwardedHeadersOptions>(options =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.All;
                    // Only loopback proxies are allowed by default.
                    // Clear that restriction because forwarders are enabled by explicit
                    // configuration.
                    options.KnownIPNetworks.Clear();
                    options.KnownProxies.Clear();
                });
            }
        }

        public static void AddCustomSecurityHeaders(this IServiceCollection services)
        {
            services.AddSecurityHeaderPolicies((policyBuilder, _) =>
            {
                policyBuilder.SetPolicySelector(context =>
                {
                    var options = context.HttpContext.RequestServices.GetService<IOptions<SecurityHeadersOptions>>().Value;
                    var formActionUri = context.HttpContext.GetScpFormActionUri() ?? string.Empty;
                    var denyFraming = context.HttpContext.Items.ContainsKey(_denyFramingKey);
                    var resourcePolicy = context.HttpContext.IsStaticFile() ? options.StaticFilesResourcePolicy : null;
                    var cacheKey = (formActionUri, denyFraming, resourcePolicy);

                    return _policyCache.GetOrAdd(cacheKey, _ => CreateSecurityHeaderPolicies(options, formActionUri, denyFraming, resourcePolicy));
                });
            });
        }

        private static HeaderPolicyCollection CreateSecurityHeaderPolicies(SecurityHeadersOptions options, string formActionUri, bool denyFraming, string resourcePolicy)
        {
            var policies = new HeaderPolicyCollection().AddDefaultSecurityHeaders();

            if (denyFraming || options.FrameOptions.EqualsIgnoreCase("Deny"))
            {
                policies.AddFrameOptionsDeny();
            }
            else if (options.FrameOptions.EqualsIgnoreCase("SameOrigin"))
            {
                policies.AddFrameOptionsSameOrigin();
            }
            else if (!string.IsNullOrEmpty(options.FrameOptions))
            {
                policies.AddFrameOptionsSameOrigin(options.FrameOptions);
            }

            // An unknown value is not checked, like the other settings of the section: the default same-site stays
            if (resourcePolicy != null && _resourcePolicies.TryGetValue(resourcePolicy, out var configureResourcePolicy))
            {
                policies.AddCrossOriginResourcePolicy(configureResourcePolicy);
            }

            policies.AddContentSecurityPolicy(builder =>
            {
                builder.AddObjectSrc().None();
                builder.AddFormAction().Self().Uri(formActionUri);
                AddFrameAncestors(builder, options, denyFraming);
            });

            return policies;
        }

        private static void AddFrameAncestors(CspBuilder builder, SecurityHeadersOptions options, bool denyFraming)
        {
            if (denyFraming || options.FrameAncestors.EqualsIgnoreCase("None"))
            {
                builder.AddFrameAncestors().None();
            }
            else if (options.FrameAncestors.EqualsIgnoreCase("Self"))
            {
                builder.AddFrameAncestors().Self();
            }
            else if (!string.IsNullOrEmpty(options.FrameAncestors))
            {
                builder.AddFrameAncestors().From(options.FrameAncestors);
            }
        }

        public static void OverrideScpFormActionUri(this HttpContext httpContext, string uri)
        {
            httpContext.Items[_scpFormActionUriKey] = uri;
        }

        /// <summary>
        /// The response can't be shown in a frame on any site, whatever the SecurityHeaders settings allow: a page
        /// where the user grants access, which another site could otherwise overlay to trick them into a click.
        /// </summary>
        public static void DenyFraming(this HttpContext httpContext)
        {
            httpContext.Items[_denyFramingKey] = true;
        }

        /// <summary>
        /// The response is a public static file, so its Cross-Origin-Resource-Policy comes from the
        /// SecurityHeaders:StaticFilesResourcePolicy setting. Only for OnPrepareResponse of a static file middleware,
        /// which runs for a file it has found: the setting must never reach an API or a page response.
        /// </summary>
        public static void ApplyStaticFilesResourcePolicy(this HttpContext httpContext)
        {
            httpContext.Items[_staticFilesResourcePolicyKey] = true;
        }

        // An error answer is not a file: one found and then not read (deleted or locked meanwhile) ends as a 404 or an error page
        private static bool IsStaticFile(this HttpContext httpContext)
        {
            return httpContext.Items.ContainsKey(_staticFilesResourcePolicyKey) && httpContext.Response.StatusCode < StatusCodes.Status400BadRequest;
        }

        public static string GetScpFormActionUri(this HttpContext httpContext)
        {
            return httpContext.Items.TryGetValue(_scpFormActionUriKey, out var value)
                ? value as string
                : null;
        }

        public static T Uri<T>(this T builder, string uri) where T : CspDirectiveBuilder
        {
            if (!string.IsNullOrWhiteSpace(uri))
            {
                builder.Sources.Add(uri);
            }

            return builder;
        }
    }
}
