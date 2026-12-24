using System;
using System.Collections.Generic;
using System.Linq;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Modularity;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Platform.Core
{
    public static class PlatformConstants
    {
        public const string UserAgent = "VirtoCommerce/3.0 (https://virtocommerce.com)";

        public static class Security
        {
            public static class ApiKeyAuthentication
            {
                /// <summary>
                /// The query-string and header parameter name the API key authentication scheme reads.
                /// </summary>
                public const string ParamName = "api_key";
            }

            public static class AuthenticationSchemes
            {
                public const string MixedScheme = "VirtoMixedAuthenticationScheme";
            }

            public static class GrantTypes
            {
                public const string Impersonate = "impersonate";
                public const string ExternalSignIn = "external_sign_in";
            }

            public static class Claims
            {
                public const string PermissionClaimType = "permission";
                public const char PermissionClaimTypeDelimiter = ';';
                public const string UserNameClaimType = "username";
                public const string LimitedPermissionsClaimType = "limited_permissions";
                public const string MemberIdClaimType = "memberId";

                /// <summary>
                /// Represents Operator User ID after impersonation 
                /// </summary>
                public const string OperatorUserId = "vc_operator_user_id";

                /// <summary>
                /// Represents Operator User Name after impersonation
                /// </summary>
                public const string OperatorUserName = "vc_operator_name";
            }

            public static class SystemRoles
            {
                public const string Customer = "__customer";
                public const string Manager = "__manager";
                public const string Administrator = "__administrator";

                /// <summary>
                /// The roles the platform gives by the account type and the administrator flag; never stored or assigned.
                /// </summary>
                public static readonly IReadOnlyList<string> All = [Customer, Manager, Administrator];

                /// <summary>
                /// True for a system role name in any case.
                /// </summary>
                public static bool IsSystemRole(string roleName)
                {
                    return All.ContainsIgnoreCase(roleName);
                }
            }

            public static class Permissions
            {
                public const string ResetCache = "cache:reset";

                public const string ChangesRead = "platform:changes:read";

                /// <summary>
                /// Read the operation log (changelog search). Not the same as <see cref="ChangesRead"/>, which only
                /// gives the cache-change signals that storefront and integration accounts poll.
                /// </summary>
                public const string ChangeLogRead = "platform:changelog:read";

                public const string AssetAccess = "platform:asset:access";
                public const string AssetDelete = "platform:asset:delete";
                public const string AssetUpdate = "platform:asset:update";
                public const string AssetCreate = "platform:asset:create";
                public const string AssetRead = "platform:asset:read";

                public const string ModuleQuery = "platform:module:read";
                public const string ModuleAccess = "platform:module:access";
                public const string ModuleManage = "platform:module:manage";

                public const string SettingQuery = "platform:setting:read";
                public const string SettingAccess = "platform:setting:access";
                public const string SettingUpdate = "platform:setting:update";

                public const string DeveloperToolsAccess = "platform:developer-tools:access";

                public const string DynamicPropertiesQuery = "platform:dynamic_properties:read";
                public const string DynamicPropertiesCreate = "platform:dynamic_properties:create";
                public const string DynamicPropertiesAccess = "platform:dynamic_properties:access";
                public const string DynamicPropertiesUpdate = "platform:dynamic_properties:update";
                public const string DynamicPropertiesDelete = "platform:dynamic_properties:delete";

                public const string SecurityQuery = "platform:security:read";
                public const string SecurityCreate = "platform:security:create";
                public const string SecurityAccess = "platform:security:access";
                public const string SecurityUpdate = "platform:security:update";
                public const string SecurityDelete = "platform:security:delete";
                public const string SecurityLoginOnBehalf = "platform:security:loginOnBehalf";
                public const string SecurityVerifyEmail = "platform:security:verifyEmail";
                public const string SecurityConfirmEmail = "platform:security:confirmEmail";
                public const string SecurityGenerateToken = "platform:security:generateToken";
                public const string SecurityVerifyToken = "platform:security:verifyToken";
                public const string SecurityRevokeToken = "platform:security:revokeToken";
                public const string SecuritySignInLogRead = "platform:security:sign_in_log:read";
                public const string SecurityOAuthApplicationsCreate = "platform:security:oauth_applications:create";
                public const string SecurityOAuthApplicationsRead = "platform:security:oauth_applications:read";
                public const string SecurityOAuthApplicationsUpdate = "platform:security:oauth_applications:update";
                public const string SecurityOAuthApplicationsDelete = "platform:security:oauth_applications:delete";

                /// <summary>Create a role (PUT roles for a role that does not exist yet).</summary>
                public const string SecurityRolesCreate = "platform:security:roles:create";
                /// <summary>Change an existing role: its name, description and permissions.</summary>
                public const string SecurityRolesUpdate = "platform:security:roles:update";
                /// <summary>Delete roles.</summary>
                public const string SecurityRolesDelete = "platform:security:roles:delete";
                /// <summary>
                /// Change the set of roles of a user. Can be limited with <see cref="VirtoCommerce.Platform.Core.Security.RoleScope"/> (role names)
                /// and <see cref="VirtoCommerce.Platform.Core.Security.AccountTypeScope"/> (account types of the users); without scopes, any role for any user.
                /// </summary>
                public const string SecurityUpdateRole = "platform:security:update:role";
                /// <summary>Change the account type (UserType) of a user.</summary>
                public const string SecurityUpdateAccountType = "platform:security:update:accounttype";
                /// <summary>Set or clear the administrator flag, and change administrator accounts.</summary>
                public const string SecurityUpdateAdministrator = "platform:security:update:administrator";
                /// <summary>
                /// Enable or disable the sign-in methods of a user (Password, SSO providers, Passkey, OTP).
                /// Can be limited with <see cref="VirtoCommerce.Platform.Core.Security.AccountTypeScope"/>.
                /// </summary>
                public const string SecurityUpdateSignInMethods = "platform:security:update:signInMethods";
                /// <summary>
                /// Manage the sign-in keys of a user within the methods enabled for it: send a set-password link to the user's
                /// email, unlink an SSO login, revoke a passkey. Can be limited with <see cref="VirtoCommerce.Platform.Core.Security.AccountTypeScope"/>.
                /// </summary>
                public const string SecurityUpdateSignInKeys = "platform:security:update:signInKeys";
                /// <summary>
                /// Give another user a new way in that the caller can use: set its password (a temporary password, a password
                /// reset, a new account with a password), change its user name or email (an SSO sign-in links an unlinked
                /// external identity to the account with that user name or email, and a set-password link goes to the email),
                /// add an external login, create or regenerate its API key. Whoever sets a password knows it, so the user must
                /// always change it at the next sign-in.
                /// Can be limited with <see cref="VirtoCommerce.Platform.Core.Security.AccountTypeScope"/>.
                /// </summary>
                public const string SecurityUpdateCredentials = "platform:security:update:credentials";

                public const string BackgroundJobsManage = "background_jobs:manage";

                [Obsolete("Backup/restore moved to the VirtoCommerce.BackupRestore module, which registers this permission. Use VirtoCommerce.BackupRestore.Core.ModuleConstants.Security.Permissions.Access. The constant is kept (with its original value) for backward compatibility.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
                public const string PlatformExportImportAccess = "platform:exportImport:access";
                [Obsolete("Backup/restore moved to the VirtoCommerce.BackupRestore module, which registers this permission. Use VirtoCommerce.BackupRestore.Core.ModuleConstants.Security.Permissions.Import. The constant is kept (with its original value) for backward compatibility.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
                public const string PlatformImport = "platform:import";
                [Obsolete("Backup/restore moved to the VirtoCommerce.BackupRestore module, which registers this permission. Use VirtoCommerce.BackupRestore.Core.ModuleConstants.Security.Permissions.Export. The constant is kept (with its original value) for backward compatibility.", DiagnosticId = "VC0015", UrlFormat = "https://docs.virtocommerce.org/products/products-virto3-versions")]
                public const string PlatformExport = "platform:export";

                public static string[] AllPermissions { get; } =
                [
                    ResetCache,
                    ChangesRead,
                    ChangeLogRead,
                    AssetAccess, AssetDelete, AssetUpdate, AssetCreate, AssetRead,
                    ModuleQuery, ModuleAccess, ModuleManage,
                    SettingQuery, SettingAccess, SettingUpdate,
                    DeveloperToolsAccess,
                    DynamicPropertiesQuery, DynamicPropertiesCreate, DynamicPropertiesAccess, DynamicPropertiesUpdate, DynamicPropertiesDelete,
                    SecurityQuery, SecurityCreate, SecurityAccess, SecurityUpdate, SecurityDelete,
                    SecurityLoginOnBehalf, SecurityVerifyEmail, SecurityConfirmEmail, SecurityGenerateToken, SecurityVerifyToken, SecurityRevokeToken, SecuritySignInLogRead,
                    SecurityOAuthApplicationsCreate, SecurityOAuthApplicationsRead, SecurityOAuthApplicationsUpdate, SecurityOAuthApplicationsDelete,
                    SecurityRolesCreate, SecurityRolesUpdate, SecurityRolesDelete,
                    SecurityUpdateRole, SecurityUpdateAccountType, SecurityUpdateAdministrator,
                    SecurityUpdateSignInMethods, SecurityUpdateSignInKeys, SecurityUpdateCredentials,
                    BackgroundJobsManage,
                    // platform:export / platform:import / platform:exportImport:access are now registered
                    // by the VirtoCommerce.BackupRestore module (same string values) — see ModuleConstants there.
                ];
            }

            public static class Changes
            {
                public const string UserUpdated = "UserUpdated";
                public const string UserPasswordChanged = "UserPasswordChanged";
                public const string RoleAdded = "RoleAdded";
                public const string RoleRemoved = "RoleRemoved";
            }
        }

        public static class Settings
        {
            public static class General
            {
                public static SettingDescriptor Languages { get; } = new()
                {
                    Name = "VirtoCommerce.Core.General.Languages",
                    GroupName = "Platform|General",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "en-US",
                    IsDictionary = true,
                    AllowedValues = new object[] { "en-US", "fr-FR", "de-DE", "ja-JP" },
                };

                public static IEnumerable<SettingDescriptor> AllGeneralSettings
                {
                    get
                    {
                        yield return Languages;
                    }
                }
            }

            public static class Security
            {
                private const string SignInLogGroup = "Platform|Sign In Log";

                public static SettingDescriptor SecurityAccountTypes { get; } = new()
                {
                    Name = "VirtoCommerce.Platform.Security.AccountTypes",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    IsDictionary = true,
                    IsLocalizable = true,
                    AllowedValues = Enum.GetNames(typeof(UserType)).ToArray<object>(),
                    DefaultValue = UserType.Customer.ToString(),
                };

                public static SettingDescriptor DefaultAccountType { get; } = new()
                {
                    Name = "VirtoCommerce.Platform.Security.DefaultAccountType",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = SecurityAccountTypes.DefaultValue,
                };

                public static SettingDescriptor AccountStatuses { get; } = new()
                {
                    Name = "VirtoCommerce.Other.AccountStatuses",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    IsDictionary = true,
                    IsLocalizable = true,
                    AllowedValues = new object[] { "New", "Approved", "Rejected", "Deleted" },
                    DefaultValue = "New",
                };

                public static SettingDescriptor DefaultAccountStatus { get; } = new()
                {
                    Name = "VirtoCommerce.Platform.Security.DefaultAccountStatus",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = AccountStatuses.DefaultValue,
                };

                public static SettingDescriptor DefaultExternalAccountStatus { get; } = new()
                {
                    Name = "VirtoCommerce.Platform.Security.DefaultExternalAccountStatus",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "Approved",
                };

                public static readonly SettingDescriptor EnablePruneExpiredTokensJob = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.EnablePruneExpiredTokensJob",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                public static readonly SettingDescriptor CronPruneExpiredTokensJob = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.CronPruneExpiredTokensJob",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.Cron,
                    DefaultValue = "0 0 */1 * *"
                };

                /// <summary>
                /// Master switch for the sign-in audit log. Login-on-behalf rows ignore it and are
                /// always written — it is the compliance anchor and must not be switchable off.
                /// </summary>
                public static SettingDescriptor SignInLogEnabled { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.SignInLogEnabled",
                    GroupName = SignInLogGroup,
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                /// <summary>
                /// How long audit rows are kept. Zero or less means keep forever: the cleanup job
                /// deletes nothing rather than treating an unset value as "delete everything".
                /// </summary>
                public static SettingDescriptor SignInLogRetentionDays { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.SignInLogRetentionDays",
                    GroupName = SignInLogGroup,
                    ValueType = SettingValueType.Integer,
                    DefaultValue = 30
                };

                public static SettingDescriptor EnableSignInLogCleanupJob { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.EnableSignInLogCleanupJob",
                    GroupName = SignInLogGroup,
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                /// <summary>
                /// Runs at 01:00 daily, off the hour so it does not contend with the other
                /// midnight maintenance jobs.
                /// </summary>
                public static SettingDescriptor CronSignInLogCleanupJob { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.CronSignInLogCleanupJob",
                    GroupName = SignInLogGroup,
                    ValueType = SettingValueType.Cron,
                    DefaultValue = "0 1 */1 * *"
                };

                public static SettingDescriptor FileExtensionsBlackList { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.FileExtensionsBlackList",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    IsDictionary = true,
                    AllowedValues = new object[] {
                        ".asax",
                        ".ascx",
                        ".master",
                        ".skin",
                        ".browser",
                        ".sitemap",
                        ".config",
                        ".cs",
                        ".csproj",
                        ".vb",
                        ".vbproj",
                        ".webinfo",
                        ".licx",
                        ".resx",
                        ".resources",
                        ".mdb",
                        ".vjsproj",
                        ".java",
                        ".jsl",
                        ".ldb",
                        ".dsdgm",
                        ".ssdgm",
                        ".lsad",
                        ".ssmap",
                        ".cd",
                        ".dsprototype",
                        ".lsaprototype",
                        ".sdm",
                        ".sdmDocument",
                        ".mdf",
                        ".ldf",
                        ".ad",
                        ".dd",
                        ".ldd",
                        ".sd",
                        ".adprototype",
                        ".lddprototype",
                        ".exclude",
                        ".refresh",
                        ".compiled",
                        ".msgx",
                        ".vsdisco",
                        ".rules",
                        ".exe"
                    },
                    DefaultValue = ".asax",
                };

                public static SettingDescriptor FileExtensionsWhiteList { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.FileExtensionsWhiteList",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.ShortText,
                    IsDictionary = true,
                    AllowedValues = Array.Empty<object>(),
                    DefaultValue = "_none", // fake default value to fix empty dictionary saving issue
                };

                /// <summary>
                /// The generated key of the fingerprints that API responses show for secret setting values.
                /// Used when VirtoCommerce:SecureSettings:FingerprintKey is not configured.
                /// </summary>
                public static SettingDescriptor SecureSettingsFingerprintKey { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.Security.SecureSettingsFingerprintKey",
                    GroupName = "Platform|Security",
                    ValueType = SettingValueType.SecureString,
                    IsHidden = true,
                };

                public static IEnumerable<SettingDescriptor> AllSettings
                {
                    get
                    {
                        yield return SecurityAccountTypes;
                        yield return DefaultAccountType;
                        yield return AccountStatuses;
                        yield return DefaultAccountStatus;
                        yield return DefaultExternalAccountStatus;
                        yield return EnablePruneExpiredTokensJob;
                        yield return CronPruneExpiredTokensJob;
                        yield return SignInLogEnabled;
                        yield return SignInLogRetentionDays;
                        yield return EnableSignInLogCleanupJob;
                        yield return CronSignInLogCleanupJob;
                        yield return FileExtensionsBlackList;
                        yield return FileExtensionsWhiteList;
                        yield return SecureSettingsFingerprintKey;
                    }
                }
            }

            public static class Setup
            {
                public static SettingDescriptor SetupStep { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.SetupStep",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = null
                };

                public static SettingDescriptor SampleDataState { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.SampleDataState",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = ExportImport.SampleDataState.Undefined
                };

                public static SettingDescriptor ModulesAutoInstallState { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.ModulesAutoInstallState",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = AutoInstallState.Undefined
                };

                public static SettingDescriptor ModulesAutoInstalled { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.ModulesAutoInstalled",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false
                };

                public static SettingDescriptor SendDiagnosticData { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.SendDiagnosticData",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                /// <summary>
                /// This setting controlled from LicenseController.
                /// </summary>
                public static SettingDescriptor TrialExpirationDate { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.TrialExpirationDate",
                    GroupName = "Platform|Setup",
                    ValueType = SettingValueType.DateTime,
                    IsHidden = true,
                };

                public static IEnumerable<SettingDescriptor> AllSettings
                {
                    get
                    {
                        yield return SetupStep;
                        yield return SampleDataState;
                        yield return ModulesAutoInstallState;
                        yield return ModulesAutoInstalled;
                        yield return SendDiagnosticData;
                        yield return TrialExpirationDate;
                    }
                }
            }

            public static class UserProfile
            {
                public static SettingDescriptor MainMenuState { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.MainMenu.State",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.Json,
                };

                public static SettingDescriptor Language { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.Language",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "en"
                };

                public static SettingDescriptor RegionalFormat { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.RegionalFormat",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.ShortText,
                    DefaultValue = "en"
                };

                public static SettingDescriptor TimeZone { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.TimeZone",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.ShortText
                };

                public static SettingDescriptor UseTimeAgo { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.UseTimeAgo",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = false
                };

                public static SettingDescriptor FullDateThreshold { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.FullDateThreshold",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.Integer,
                };

                public static SettingDescriptor FullDateThresholdUnit { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.FullDateThresholdUnit",
                    ValueType = SettingValueType.ShortText,
                    GroupName = "Platform|User Profile",
                    DefaultValue = "Never",
                    AllowedValues = new object[]
                                {
                                    "Never",
                                    "Seconds",
                                    "Minutes",
                                    "Hours",
                                    "Days",
                                    "Weeks",
                                    "Months",
                                    "Quarters",
                                    "Years"
                                }
                };

                public static SettingDescriptor ShowMeridian { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.ShowMeridian",
                    GroupName = "Platform|User Profile",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                public static IEnumerable<SettingDescriptor> AllSettings
                {
                    get
                    {
                        yield return MainMenuState;
                        yield return Language;
                        yield return RegionalFormat;
                        yield return TimeZone;
                        yield return UseTimeAgo;
                        yield return FullDateThreshold;
                        yield return FullDateThresholdUnit;
                        yield return ShowMeridian;
                    }
                }
            }

            public static class UserInterface
            {
                public static SettingDescriptor Customization { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.Customization",
                    GroupName = "Platform|User Interface",
                    ValueType = SettingValueType.Json,
                    DefaultValue = "{\n" +
                                               "  \"title\": \"Virto Commerce\",\n" +
                                               "  \"subtitle\": \"Your store at a glance\",\n" +
                                               "  \"logo\": \"/images/logo.png\",\n" +
                                               "  \"contrast_logo\": \"/images/logo-small.svg\"\n" +
                                               "}"
                };

                public static SettingDescriptor WidgetColorMarkers { get; } = new SettingDescriptor
                {
                    Name = "VirtoCommerce.Platform.UI.WidgetColorMarkers",
                    GroupName = "Platform|User Interface",
                    ValueType = SettingValueType.Boolean,
                    DefaultValue = true
                };

                public static IEnumerable<SettingDescriptor> AllSettings
                {
                    get
                    {
                        yield return Customization;
                        yield return WidgetColorMarkers;
                    }
                }
            }

            public static IEnumerable<SettingDescriptor> AllSettings =>
                General.AllGeneralSettings
                .Concat(Security.AllSettings)
                .Concat(Setup.AllSettings)
                .Concat(UserProfile.AllSettings)
                .Concat(UserInterface.AllSettings);
        }

        public static class Swagger
        {
            /// <summary>
            /// The path prefix, without a leading slash, under which Swagger UI and the documents are served.
            /// </summary>
            public const string RoutePrefix = "docs";
        }
    }
}
