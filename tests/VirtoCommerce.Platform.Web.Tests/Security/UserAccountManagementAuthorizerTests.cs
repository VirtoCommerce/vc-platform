using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using static VirtoCommerce.Platform.Web.Tests.Security.UserSecurityTestData;
using Permissions = VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Web.Tests.Security
{
    public class UserAccountManagementAuthorizerTests
    {
        private static UserAccountManagementAuthorizer CreateAuthorizer()
        {
            return new UserAccountManagementAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions()));
        }

        private static ApplicationUser Account(string accountType, bool isAdministrator = false)
        {
            return new ApplicationUser { Id = "target", UserName = "target", UserType = accountType, IsAdministrator = isAdministrator };
        }

        [Fact]
        public void WithoutRoles_NeedsNoRolePermission()
        {
            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), []).Should().BeEmpty();
        }

        [Fact]
        public void WithRoles_WithoutUpdateRole_IsDenied()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), Roles("Operator"));

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        // VCST-7360 QA: revoking a key of an account with roles assigns no role, so the reason must not talk about assigning
        [Fact]
        public void WithRoles_WithoutUpdateRole_SaysThatManagingTheAccountNeedsIt()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), Account("Manager"), Roles("Operator", "Catalog viewer"));

            denials.Should().ContainSingle().Which.Should().StartWith("Managing an account that has roles").And.Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void RolesInScope_IsAllowed()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(RoleScope), "Catalog viewer"), (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, Account("Customer"), Roles("operator", "Catalog viewer")).Should().BeEmpty();
        }

        [Fact]
        public void WithARoleOutOfScope_IsDenied()
        {
            // A support user may not take over an account that has more than it could grant, such as a security manager
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, Account("Customer"), Roles("Operator", "Security manager"));

            denials.Should().ContainSingle().Which.Should().Contain("Security manager");
        }

        [Fact]
        public void OfAnotherAccountType_IsDenied()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, Account("Manager"), Roles("Operator")).Should().ContainSingle().Which.Should().Contain("Manager");
        }

        [Fact]
        public void UnscopedUpdateRole_AllowsAnyRolesWithoutUserManagementPermissions()
        {
            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), Account("Manager"), Roles("Store admin", "Catalog manager")).Should().BeEmpty();
        }

        // QA: the takeover is also possible through an account whose role has a permission the principal lacks
        [Fact]
        public void RoleWithAPermissionThePrincipalLacks_IsDenied()
        {
            var keeper = Role("Admin keeper", Permission(Permissions.SecurityUpdateAdministrator));

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), Account("Customer"), [keeper])
                .Should().ContainSingle().Which.Should().Contain("'Admin keeper'").And.Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void RoleWithPermissionsThePrincipalHas_IsAllowed()
        {
            var keeper = Role("Admin keeper", Permission(Permissions.SecurityUpdateAdministrator));

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole, Permissions.SecurityUpdateAdministrator), Account("Customer"), [keeper])
                .Should().BeEmpty();
        }

        // Review: a stored role named like a system role does not give the system role, but it gives its permissions
        [Fact]
        public void StoredRoleNamedLikeASystemRole_IsCheckedLikeOthers()
        {
            var authorizer = CreateAuthorizer();
            var namedLikeAdministrator = Role(PlatformConstants.Security.SystemRoles.Administrator, Permission(Permissions.SecurityUpdateAdministrator));

            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), Roles(PlatformConstants.Security.SystemRoles.Customer))
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateRole), Account("Customer"), [namedLikeAdministrator])
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void LimitedPermissions_AdministratorAccountNeedsUpdateAdministratorInTheList()
        {
            var admin = Account("Administrator", isAdministrator: true);

            CreateAuthorizer().GetDenialReasons(LimitedPrincipal([Permissions.SecurityUpdate], Permissions.SecurityUpdate, Permissions.SecurityUpdateAdministrator), admin, [])
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void Administrator_NeedsUpdateAdministrator()
        {
            var authorizer = CreateAuthorizer();
            var admin = Account("Administrator", isAdministrator: true);

            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateRole), admin, []).Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateAdministrator), admin, Roles("Anything")).Should().BeEmpty();
            authorizer.GetDenialReasons(Administrator(), admin, Roles("Anything")).Should().BeEmpty();
        }

        [Fact]
        public void ScopesOfDifferentRolesOfThePrincipal_AreNotCombined()
        {
            var principal = Principal(
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")),
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Store admin"), (nameof(AccountTypeScope), "Manager")));

            CreateAuthorizer().GetDenialReasons(principal, Account("Customer"), Roles("Store admin")).Should().ContainSingle();
            CreateAuthorizer().GetDenialReasons(principal, Account("Customer"), Roles("Operator")).Should().BeEmpty();
        }
    }
}
