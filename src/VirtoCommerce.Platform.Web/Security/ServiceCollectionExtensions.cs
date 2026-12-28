using System;
using System.Collections.Concurrent;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NetEscapades.AspNetCore.SecurityHeaders.Headers.ContentSecurityPolicy;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Security.Captcha;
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
        private const string _sandboxKey = "Security-Headers-Sandbox";
        private static readonly ConcurrentDictionary<string, HeaderPolicyCollection> _policyCache = new();

        public static IServiceCollection AddSecurityServices(this IServiceCollection services, Action<AuthorizationOptions> setupAction = null)
        {
            services.AddTransient<ISecurityRepository, SecurityRepository>();
            services.AddTransient<Func<ISecurityRepository>>(provider => () => provider.CreateScope().ServiceProvider.GetService<ISecurityRepository>());

            // TryAdd so a project can register its own key format or hash before the platform does.
            services.TryAddSingleton<IApiKeyHasher, Sha256ApiKeyHasher>();
            // No captcha until a captcha module registers its own guard
            services.TryAddSingleton<ICaptchaGuard, NullCaptchaGuard>();
            services.TryAddSingleton<IApiKeyGenerator, DefaultApiKeyGenerator>();
            services.AddSingleton<IUserApiKeyService, UserApiKeyService>();
            services.TryAddSingleton<IUserSecurityChangeAuthorizer, UserSecurityChangeAuthorizer>();
            services.TryAddSingleton<IUserAccountManagementAuthorizer, UserAccountManagementAuthorizer>();
            services.TryAddSingleton<IUserSignInMethodsAuthorizer, UserSignInMethodsAuthorizer>();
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
            services.AddSingleton<IUserAuthenticationService, UserAuthenticationService>();
            services.AddSingleton<IUserSignInMethodValidator, UserSignInMethodValidator>();

            if (setupAction != null)
            {
                services.Configure(setupAction);
            }

            services.AddSingleton<LogChangesUserChangedEventHandler>();
            services.AddSingleton<LogUserSignInEventHandler>();
            services.AddSingleton<SignInTelemetryEventHandler>();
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
            services.AddForwardedHeaders(configuration: null);
        }

        /// <summary>
        /// Applies forwarded headers when ASPNETCORE_FORWARDEDHEADERS_ENABLED is true: from the proxies listed in the
        /// <c>ForwardedHeaders</c> configuration section (<see cref="ForwardedHeadersTrustOptions"/>), or from any address when none is listed.
        /// </summary>
        public static void AddForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
        {
            // https://docs.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-6.0
            if (!Environment.GetEnvironmentVariable("ASPNETCORE_FORWARDEDHEADERS_ENABLED").EqualsIgnoreCase("true"))
            {
                return;
            }

            var trustOptions = services.AddOptions<ForwardedHeadersTrustOptions>();
            if (configuration != null)
            {
                trustOptions.Bind(configuration.GetSection(ForwardedHeadersTrustOptions.SectionName));
            }
            trustOptions
                .Validate(x => x.IsValid(), $"{ForwardedHeadersTrustOptions.SectionName}:KnownProxies must list IP addresses and {ForwardedHeadersTrustOptions.SectionName}:KnownIPNetworks networks in CIDR notation.")
                .ValidateOnStart();

            services.AddOptions<ForwardedHeadersOptions>()
                .Configure<IOptions<ForwardedHeadersTrustOptions>>((options, trust) =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.All;
                    // Only loopback proxies are allowed by default. Forwarders are enabled by explicit configuration:
                    // trust the configured proxies, or any address when none is configured.
                    options.KnownIPNetworks.Clear();
                    options.KnownProxies.Clear();

                    foreach (var proxy in trust.Value.GetKnownProxies())
                    {
                        options.KnownProxies.Add(proxy);
                    }

                    foreach (var network in trust.Value.GetKnownIPNetworks())
                    {
                        options.KnownIPNetworks.Add(network);
                    }
                });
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
                    var sandbox = context.HttpContext.IsSandboxRequested();
                    var cacheKey = $"{formActionUri}{(denyFraming ? " deny-framing" : string.Empty)}{(sandbox ? " sandbox" : string.Empty)}";

                    return _policyCache.GetOrAdd(cacheKey, _ => CreateSecurityHeaderPolicies(options, formActionUri, denyFraming, sandbox));
                });
            });
        }

        private static HeaderPolicyCollection CreateSecurityHeaderPolicies(SecurityHeadersOptions options, string formActionUri, bool denyFraming, bool sandbox)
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

            policies.AddContentSecurityPolicy(builder =>
            {
                builder.AddObjectSrc().None();
                builder.AddFormAction().Self().Uri(formActionUri);
                AddFrameAncestors(builder, options, denyFraming);

                if (sandbox)
                {
                    builder.AddSandbox();
                }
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
        /// The response is a document that must not run script or share the platform's origin when opened:
        /// its Content-Security-Policy gets the sandbox directive (uploaded content and asset files).
        /// </summary>
        public static void SandboxDocument(this HttpContext httpContext)
        {
            httpContext.Items[_sandboxKey] = true;
        }

        /// <summary>
        /// True when the response must get the sandbox directive: <see cref="SandboxDocument"/> was called, or the endpoint
        /// already set a Content-Security-Policy with the sandbox directive (for example, a module returning an uploaded
        /// file). The platform's policy replaces that header when the response starts and keeps the directive.
        /// </summary>
        public static bool IsSandboxRequested(this HttpContext httpContext)
        {
            if (httpContext.Items.ContainsKey(_sandboxKey))
            {
                return true;
            }

            var policy = httpContext.Response.Headers.ContentSecurityPolicy.ToString();

            return policy
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(directive => GetDirectiveName(directive).Equals("sandbox", StringComparison.OrdinalIgnoreCase));
        }

        // a directive is its name, then its values separated by spaces
        private static string GetDirectiveName(string directive)
        {
            var separator = directive.IndexOf(' ');

            return separator < 0 ? directive : directive[..separator];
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
