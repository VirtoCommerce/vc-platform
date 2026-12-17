using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using EntityFrameworkCore.Triggers;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Data.Extensions;
using VirtoCommerce.Platform.Data.Infrastructure;
using VirtoCommerce.Platform.Security.Model;
using VirtoCommerce.Platform.Security.Model.OpenIddict;
using VirtoCommerce.Platform.Security.SignInLog;
using static VirtoCommerce.Platform.Data.Infrastructure.DbContextBase;

namespace VirtoCommerce.Platform.Security.Repositories
{
    public class SecurityDbContext : IdentityDbContext<ApplicationUser, Role, string>
    {
        public SecurityDbContext(DbContextOptions<SecurityDbContext> options)
            : base(options)
        {
        }

        protected SecurityDbContext(DbContextOptions options)
            : base(options)
        {
        }

        public static void ConfigureIdentityOptions(IdentityOptions options)
        {
            options.Stores.MaxLengthForKeys = 128;
            options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);

            // The base context reads IdentityOptions from the application service provider, which design-time factories do not set
            if (optionsBuilder.Options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider == null)
            {
                var serviceProvider = new ServiceCollection()
                    .Configure<IdentityOptions>(ConfigureIdentityOptions)
                    .BuildServiceProvider();

                optionsBuilder.UseApplicationServiceProvider(serviceProvider);
            }
        }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            base.ConfigureConventions(configurationBuilder);

            configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.UseOpenIddict<VirtoOpenIddictEntityFrameworkCoreApplication,
                VirtoOpenIddictEntityFrameworkCoreAuthorization,
                VirtoOpenIddictEntityFrameworkCoreScope,
                VirtoOpenIddictEntityFrameworkCoreToken,
                string>();

            builder.Entity<UserApiKeyEntity>().ToAuditableEntityTable("UserApiKey");
            builder.Entity<UserApiKeyEntity>().Property(x => x.ApiKey).HasMaxLength(Length128);
            builder.Entity<UserApiKeyEntity>().HasIndex(x => new { x.ApiKey }).IsUnique();
            builder.Entity<UserApiKeyEntity>().Property(x => x.ApiKeyHash).HasMaxLength(Length256);
            builder.Entity<UserApiKeyEntity>().Property(x => x.ApiKeyHint).HasMaxLength(Length32);
            builder.Entity<UserApiKeyEntity>().HasIndex(x => new { x.ApiKeyHash }).IsUnique();

            builder.Entity<UserPasswordHistoryEntity>().ToAuditableEntityTable("AspNetUserPasswordsHistory");
            builder.Entity<UserPasswordHistoryEntity>().HasIndex(x => new { x.UserId });
            builder.Entity<UserPasswordHistoryEntity>()
                .HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(uh => uh.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UserAuthenticationSchemeEntity>().ToAuditableEntityTable("PlatformUserAuthenticationScheme");
            builder.Entity<UserAuthenticationSchemeEntity>().HasIndex(x => new { x.UserId, x.Name }).IsUnique();
            builder.Entity<UserAuthenticationSchemeEntity>()
                .HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<UserSignInLogEntity>().ToEntityTable("UserSignInLog");
            builder.Entity<UserSignInLogEntity>().Property(x => x.UserName).HasMaxLength(Length256);
            builder.Entity<UserSignInLogEntity>().Property(x => x.UserId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.FailureReason).HasMaxLength(Length64);
            builder.Entity<UserSignInLogEntity>().Property(x => x.SignInType).HasMaxLength(Length32).IsRequired();
            builder.Entity<UserSignInLogEntity>().Property(x => x.Provider).HasMaxLength(Length128);
            builder.Entity<UserSignInLogEntity>().Property(x => x.OperatorUserId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.OperatorUserName).HasMaxLength(Length256);
            builder.Entity<UserSignInLogEntity>().Property(x => x.IpAddress).HasMaxLength(Length64);
            builder.Entity<UserSignInLogEntity>().Property(x => x.Host).HasMaxLength(Length256);
            builder.Entity<UserSignInLogEntity>().Property(x => x.UserAgent).HasMaxLength(Length512);
            builder.Entity<UserSignInLogEntity>().Property(x => x.ClientId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.SessionId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.StoreId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.StoreName).HasMaxLength(Length256);
            builder.Entity<UserSignInLogEntity>().Property(x => x.MemberId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.OrganizationId).HasMaxLength(IdLength);
            builder.Entity<UserSignInLogEntity>().Property(x => x.OrganizationName).HasMaxLength(Length256);

            // Four indexes only. Each one is write amplification on the highest-insert table in the
            // system; the deferred ones (Succeeded, StoreId, OrganizationId) are added once real query
            // patterns exist.
            // There is deliberately no foreign key to ApplicationUser: rows must survive user deletion,
            // because an audit trail that disappears with the account is not an audit trail.
            builder.Entity<UserSignInLogEntity>().HasIndex(x => x.CreatedDate);
            builder.Entity<UserSignInLogEntity>().HasIndex(x => new { x.UserId, x.CreatedDate });
            builder.Entity<UserSignInLogEntity>().HasIndex(x => new { x.IpAddress, x.CreatedDate });

            // SessionId earns its keep despite being null on almost every row: UserSessionsSearchService
            // joins on it to mark impersonated sessions, and that runs on an interactive blade against
            // the largest table here. Without it, opening Active Sessions scans the whole log.
            builder.Entity<UserSignInLogEntity>().HasIndex(x => x.SessionId);

            // Customize the ASP.NET Identity model and override the defaults if needed.
            // For example, you can rename the ASP.NET Identity table names and more.
            // Add your customizations after calling base.OnModelCreating(builder);
            builder.Entity<ApplicationUser>().Ignore(x => x.Password);
            builder.Entity<ApplicationUser>().Ignore(x => x.Roles);
            builder.Entity<ApplicationUser>().Ignore(x => x.Logins);
            builder.Entity<ApplicationUser>().Property(x => x.Id).HasMaxLength(IdLength).ValueGeneratedOnAdd();
            builder.Entity<ApplicationUser>().Property(x => x.UserType).HasMaxLength(Length64);
            builder.Entity<ApplicationUser>().Property(x => x.Status).HasMaxLength(Length64);
            builder.Entity<ApplicationUser>().Property(x => x.PhotoUrl).HasMaxLength(UrlLength);
            builder.Entity<ApplicationUser>().Property(x => x.StoreId).HasMaxLength(IdLength);
            builder.Entity<ApplicationUser>().Property(x => x.MemberId).HasMaxLength(IdLength);

            builder.Entity<Role>().Ignore(x => x.Permissions);
            builder.Entity<Role>().Property(x => x.Id).HasMaxLength(IdLength).ValueGeneratedOnAdd();

            builder.Entity<IdentityUserClaim<string>>().Property(x => x.UserId).HasMaxLength(IdLength);

            builder.Entity<IdentityRoleClaim<string>>().Property(x => x.RoleId).HasMaxLength(IdLength);

            builder.Entity<IdentityUserLogin<string>>().Property(x => x.UserId).HasMaxLength(IdLength);
            builder.Entity<IdentityUserLogin<string>>().Property(x => x.LoginProvider).HasMaxLength(Length128);
            builder.Entity<IdentityUserLogin<string>>().Property(x => x.ProviderKey).HasMaxLength(Length128);

            builder.Entity<IdentityUserToken<string>>().Property(x => x.UserId).HasMaxLength(IdLength);
            builder.Entity<IdentityUserToken<string>>().Property(x => x.LoginProvider).HasMaxLength(Length128);
            builder.Entity<IdentityUserToken<string>>().Property(x => x.Name).HasMaxLength(Length128);

            builder.Entity<IdentityUserRole<string>>().Property(x => x.UserId).HasMaxLength(IdLength);
            builder.Entity<IdentityUserRole<string>>().Property(x => x.RoleId).HasMaxLength(IdLength);
            builder.Entity<IdentityUserRole<string>>(userRole =>
            {
                userRole.HasOne<Role>()
                    .WithMany(r => r.UserRoles)
                    .HasForeignKey(ur => ur.RoleId);

                userRole.HasOne<ApplicationUser>()
                    .WithMany(r => r.UserRoles)
                    .HasForeignKey(ur => ur.UserId);
            });

            builder.Entity<ServerCertificateEntity>().ToEntityTable(nameof(ServerCertificate));
            builder.Entity<ServerCertificateEntity>().Property(x => x.PrivateKeyCertPassword).HasMaxLength(Length128);

            // Allows configuration for an entity type for different database types.
            // Applies configuration from all <see cref="IEntityTypeConfiguration{TEntity}" in VirtoCommerce.Platform.Data.XXX project. /> 
            switch (Database.ProviderName)
            {
                case "Pomelo.EntityFrameworkCore.MySql":
                    const string mySqlAssemblyName = "VirtoCommerce.Platform.Data.MySql";
                    builder.ApplyConfigurationsFromAssembly(Assembly.Load(mySqlAssemblyName), type => IsSecurityDBContextEntity(type, mySqlAssemblyName));
                    break;
                case "Npgsql.EntityFrameworkCore.PostgreSQL":
                    const string postgreSqlAssemblyName = "VirtoCommerce.Platform.Data.PostgreSql";
                    builder.ApplyConfigurationsFromAssembly(Assembly.Load(postgreSqlAssemblyName), type => IsSecurityDBContextEntity(type, postgreSqlAssemblyName));
                    break;
                case "Microsoft.EntityFrameworkCore.SqlServer":
                    const string sqlServerAssemblyName = "VirtoCommerce.Platform.Data.SqlServer";
                    builder.ApplyConfigurationsFromAssembly(Assembly.Load(sqlServerAssemblyName), type => IsSecurityDBContextEntity(type, sqlServerAssemblyName));
                    break;
            }
        }

        #region override Save*** methods to catch save events in Triggers, otherwise ApplicationUser will not be caught because SecurityDbContext can't inherit DbContextWithTriggers
        public override int SaveChanges()
        {
            return this.SaveChangesWithTriggers(base.SaveChanges, acceptAllChangesOnSuccess: true);
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            return this.SaveChangesWithTriggers(base.SaveChanges, acceptAllChangesOnSuccess);
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            return this.SaveChangesWithTriggersAsync(base.SaveChangesAsync, true, cancellationToken);
        }

        public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            return this.SaveChangesWithTriggersAsync(base.SaveChangesAsync, acceptAllChangesOnSuccess, cancellationToken);
        }
        #endregion

        private static bool IsSecurityDBContextEntity(Type type, string assemblyName)
        {
            return type.Namespace != null &&
                type.Namespace == $"{assemblyName}.EntityConfigurations.Security";
        }
    }
}
