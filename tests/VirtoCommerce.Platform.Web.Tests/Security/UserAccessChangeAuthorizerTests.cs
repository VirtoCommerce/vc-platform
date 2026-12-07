using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core;
using VirtoCommerce.Platform.Core.Security;
using VirtoCommerce.Platform.Web.Security;
using Xunit;
using Permissions = VirtoCommerce.Platform.Core.PlatformConstants.Security.Permissions;

namespace VirtoCommerce.Platform.Web.Tests.Security
{
    public class UserAccessChangeAuthorizerTests
    {
        private static UserAccessChangeAuthorizer CreateAuthorizer()
        {
            return new UserAccessChangeAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions()));
        }

        private static ClaimsPrincipal Principal(params string[] permissionClaims)
        {
            var claims = permissionClaims.Select(x => new Claim(PlatformConstants.Security.Claims.PermissionClaimType, x)).ToList();
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "test", "name", "role"));
        }

        private static ClaimsPrincipal Administrator()
        {
            return new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("role", PlatformConstants.Security.SystemRoles.Administrator)], "test", "name", "role"));
        }

        private static string Scoped(string permission, params (string Type, string Scope)[] scopes)
        {
            var json = string.Join(",", scopes.Select(x => $"{{\"Type\":\"{x.Type}\",\"Scope\":\"{x.Scope}\"}}"));
            return $"{permission}|[{json}]";
        }

        private static UserAccessChange RolesChange(string userType, IList<string> added, IList<string> removed = null)
        {
            return new UserAccessChange
            {
                StoredUserType = userType,
                NewUserType = userType,
                AddedRoles = added,
                RemovedRoles = removed ?? [],
            };
        }

        [Fact]
        public void NoAccessChange_NeedsNoPermission()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), RolesChange("Manager", []));

            denials.Should().BeEmpty();
        }

        [Fact]
        public void RolesChange_WithoutPermission_IsRefused()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), RolesChange("Manager", ["Operator"]));

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void RolesChange_UnscopedPermission_AllowsAnyRoleAndAccountType()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), RolesChange("Manager", ["Store admin"], ["Operator"]));

            denials.Should().BeEmpty();
        }

        [Theory]
        [InlineData("Operator", true)]
        [InlineData("operator", true)]
        [InlineData("Store admin", false)]
        public void RolesChange_RoleScope_AllowsOnlyListedRoles(string role, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(RoleScope), "Catalog viewer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange("Manager", [role]));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_RoleScope_AlsoLimitsRemoval()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange("Manager", ["Operator"], ["Store admin"]));

            denials.Should().ContainSingle().Which.Should().Contain("Store admin");
        }

        [Theory]
        [InlineData("Customer", true)]
        [InlineData(null, true)]
        [InlineData("Manager", false)]
        public void RolesChange_AccountTypeScope_AllowsOnlyListedAccountTypes(string userType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange(userType, ["Operator"]));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Theory]
        [InlineData("Operator", "Customer", true)]
        [InlineData("Operator", "Manager", false)]
        [InlineData("Store admin", "Customer", false)]
        public void RolesChange_RoleAndAccountTypeScopes_MustBothMatch(string role, string userType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange(userType, [role]));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_SeveralGrants_AnyOfThemMayAllowARole()
        {
            // Two roles of the principal grant the permission with different scopes
            var principal = Principal(
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")),
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Catalog viewer"), (nameof(AccountTypeScope), "Manager")));

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(principal, RolesChange("Manager", ["Catalog viewer"])).Should().BeEmpty();
            authorizer.GetDenialReasons(principal, RolesChange("Manager", ["Operator"])).Should().ContainSingle();
        }

        [Fact]
        public void RolesChange_WithAccountTypeChange_BothTypesMustBeInScope()
        {
            var principal = Principal(
                Permissions.SecurityUpdateAccountType,
                Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var change = new UserAccessChange
            {
                StoredUserType = "Customer",
                NewUserType = "Manager",
                AddedRoles = ["Operator"],
            };

            CreateAuthorizer().GetDenialReasons(principal, change).Should().ContainSingle().Which.Should().Contain("Operator");
        }

        [Fact]
        public void AccountTypeChange_WithoutPermission_IsRefused()
        {
            var change = new UserAccessChange { StoredUserType = "Customer", NewUserType = "Manager" };

            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), change);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAccountType);
        }

        [Fact]
        public void AccountTypeChange_WithPermission_IsAllowed()
        {
            var change = new UserAccessChange { StoredUserType = "Customer", NewUserType = "Manager" };

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateAccountType), change).Should().BeEmpty();
        }

        [Fact]
        public void AccountType_EmptyIsCustomer()
        {
            var change = new UserAccessChange { StoredUserType = null, NewUserType = "Customer" };

            CreateAuthorizer().GetDenialReasons(Principal(), change).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_AnyAccountType_NeedsNoAccountTypePermission()
        {
            var change = new UserAccessChange { IsUserCreation = true, NewUserType = "Manager" };

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate), change).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_Roles_AreCheckedAgainstTheNewAccountType()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(principal, new UserAccessChange { IsUserCreation = true, NewUserType = "Customer", AddedRoles = ["Operator"] }).Should().BeEmpty();
            authorizer.GetDenialReasons(principal, new UserAccessChange { IsUserCreation = true, NewUserType = "Manager", AddedRoles = ["Operator"] }).Should().ContainSingle();
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void AdministratorFlagChange_WithoutPermission_IsRefused(bool stored, bool requested)
        {
            var change = new UserAccessChange { StoredIsAdministrator = stored, NewIsAdministrator = requested };

            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), change);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void AdministratorAccount_AnyChange_NeedsPermission()
        {
            var change = new UserAccessChange { StoredIsAdministrator = true, NewIsAdministrator = true };

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdate), change).Should().ContainSingle();
            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateAdministrator), change).Should().BeEmpty();
        }

        [Fact]
        public void NewAdministrator_WithoutPermission_IsRefused()
        {
            var change = new UserAccessChange { IsUserCreation = true, NewIsAdministrator = true };

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate), change).Should().ContainSingle();
        }

        [Fact]
        public void Administrator_IsNotChecked()
        {
            var change = new UserAccessChange
            {
                StoredIsAdministrator = true,
                NewIsAdministrator = false,
                StoredUserType = "Customer",
                NewUserType = "Manager",
                AddedRoles = ["Anything"],
            };

            CreateAuthorizer().GetDenialReasons(Administrator(), change).Should().BeEmpty();
        }

        private static ApplicationUser Account(string userType, bool isAdministrator = false)
        {
            return new ApplicationUser { Id = "target", UserName = "target", UserType = userType, IsAdministrator = isAdministrator };
        }

        [Fact]
        public void ManageUser_WithoutRoles_NeedsNoRolePermission()
        {
            CreateAuthorizer().GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), []).Should().BeEmpty();
        }

        [Fact]
        public void ManageUser_WithRoles_WithoutUpdateRole_IsDenied()
        {
            var denials = CreateAuthorizer().GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), ["Operator"]);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void ManageUser_RolesInScope_IsAllowed()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, ("RoleScope", "Operator"), ("RoleScope", "Catalog viewer"), ("AccountTypeScope", "Customer")));

            CreateAuthorizer().GetUserManagementDenialReasons(principal, Account("Customer"), ["operator", "Catalog viewer"]).Should().BeEmpty();
        }

        [Fact]
        public void ManageUser_WithARoleOutOfScope_IsDenied()
        {
            // a support user may not take over an account that holds more than it could grant, e.g. a security manager
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, ("RoleScope", "Operator"), ("AccountTypeScope", "Customer")));

            var denials = CreateAuthorizer().GetUserManagementDenialReasons(principal, Account("Customer"), ["Operator", "Security manager"]);

            denials.Should().ContainSingle().Which.Should().Contain("Security manager");
        }

        [Fact]
        public void ManageUser_OfAnotherAccountType_IsDenied()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, ("RoleScope", "Operator"), ("AccountTypeScope", "Customer")));

            CreateAuthorizer().GetUserManagementDenialReasons(principal, Account("Manager"), ["Operator"]).Should().ContainSingle().Which.Should().Contain("Manager");
        }

        [Fact]
        public void ManageUser_UnscopedUpdateRole_AllowsAnyRoles()
        {
            CreateAuthorizer().GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdateRole), Account("Manager"), ["Store admin", "Security manager"]).Should().BeEmpty();
        }

        [Fact]
        public void ManageUser_SystemRoleNames_AreNotChecked()
        {
            CreateAuthorizer().GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdate), Account("Customer"), [PlatformConstants.Security.SystemRoles.Customer]).Should().BeEmpty();
        }

        [Fact]
        public void ManageUser_Administrator_NeedsUpdateAdministrator()
        {
            var authorizer = CreateAuthorizer();
            var admin = Account("Administrator", isAdministrator: true);

            authorizer.GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdateRole), admin, []).Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
            authorizer.GetUserManagementDenialReasons(Principal(Permissions.SecurityUpdateAdministrator), admin, ["Anything"]).Should().BeEmpty();
            authorizer.GetUserManagementDenialReasons(Administrator(), admin, ["Anything"]).Should().BeEmpty();
        }

        [Fact]
        public void ManageUser_ScopesOfDifferentGrants_AreNotCombined()
        {
            var principal = Principal(
                Scoped(Permissions.SecurityUpdateRole, ("RoleScope", "Operator"), ("AccountTypeScope", "Customer")),
                Scoped(Permissions.SecurityUpdateRole, ("RoleScope", "Store admin"), ("AccountTypeScope", "Manager")));

            CreateAuthorizer().GetUserManagementDenialReasons(principal, Account("Customer"), ["Store admin"]).Should().ContainSingle();
            CreateAuthorizer().GetUserManagementDenialReasons(principal, Account("Customer"), ["Operator"]).Should().BeEmpty();
        }

        [Fact]
        public void CanManageAdministrators()
        {
            var authorizer = CreateAuthorizer();

            authorizer.CanManageAdministrators(Principal(Permissions.SecurityUpdate)).Should().BeFalse();
            authorizer.CanManageAdministrators(Principal(Permissions.SecurityUpdateAdministrator)).Should().BeTrue();
            authorizer.CanManageAdministrators(Administrator()).Should().BeTrue();
        }
    }
}
