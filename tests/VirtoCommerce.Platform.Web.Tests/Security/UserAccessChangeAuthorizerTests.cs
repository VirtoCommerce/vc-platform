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
            var refusals = CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdate), RolesChange("Manager", []));

            refusals.Should().BeEmpty();
        }

        [Fact]
        public void RolesChange_WithoutPermission_IsRefused()
        {
            var refusals = CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdate), RolesChange("Manager", ["Operator"]));

            refusals.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void RolesChange_UnscopedPermission_AllowsAnyRoleAndAccountType()
        {
            var refusals = CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdateRole), RolesChange("Manager", ["Store admin"], ["Operator"]));

            refusals.Should().BeEmpty();
        }

        [Theory]
        [InlineData("Operator", true)]
        [InlineData("operator", true)]
        [InlineData("Store admin", false)]
        public void RolesChange_RoleScope_AllowsOnlyListedRoles(string role, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(RoleScope), "Catalog viewer")));

            var refusals = CreateAuthorizer().GetRefusals(principal, RolesChange("Manager", [role]));

            refusals.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_RoleScope_AlsoLimitsRemoval()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            var refusals = CreateAuthorizer().GetRefusals(principal, RolesChange("Manager", ["Operator"], ["Store admin"]));

            refusals.Should().ContainSingle().Which.Should().Contain("Store admin");
        }

        [Theory]
        [InlineData("Customer", true)]
        [InlineData(null, true)]
        [InlineData("Manager", false)]
        public void RolesChange_AccountTypeScope_AllowsOnlyListedAccountTypes(string userType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var refusals = CreateAuthorizer().GetRefusals(principal, RolesChange(userType, ["Operator"]));

            refusals.Should().HaveCount(allowed ? 0 : 1);
        }

        [Theory]
        [InlineData("Operator", "Customer", true)]
        [InlineData("Operator", "Manager", false)]
        [InlineData("Store admin", "Customer", false)]
        public void RolesChange_RoleAndAccountTypeScopes_MustBothMatch(string role, string userType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var refusals = CreateAuthorizer().GetRefusals(principal, RolesChange(userType, [role]));

            refusals.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_SeveralGrants_AnyOfThemMayAllowARole()
        {
            // Two roles of the principal grant the permission with different scopes
            var principal = Principal(
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")),
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Catalog viewer"), (nameof(AccountTypeScope), "Manager")));

            var authorizer = CreateAuthorizer();

            authorizer.GetRefusals(principal, RolesChange("Manager", ["Catalog viewer"])).Should().BeEmpty();
            authorizer.GetRefusals(principal, RolesChange("Manager", ["Operator"])).Should().ContainSingle();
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

            CreateAuthorizer().GetRefusals(principal, change).Should().ContainSingle().Which.Should().Contain("Operator");
        }

        [Fact]
        public void AccountTypeChange_WithoutPermission_IsRefused()
        {
            var change = new UserAccessChange { StoredUserType = "Customer", NewUserType = "Manager" };

            var refusals = CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdate), change);

            refusals.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAccountType);
        }

        [Fact]
        public void AccountTypeChange_WithPermission_IsAllowed()
        {
            var change = new UserAccessChange { StoredUserType = "Customer", NewUserType = "Manager" };

            CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdateAccountType), change).Should().BeEmpty();
        }

        [Fact]
        public void AccountType_EmptyIsCustomer()
        {
            var change = new UserAccessChange { StoredUserType = null, NewUserType = "Customer" };

            CreateAuthorizer().GetRefusals(Principal(), change).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_AnyAccountType_NeedsNoAccountTypePermission()
        {
            var change = new UserAccessChange { IsNew = true, NewUserType = "Manager" };

            CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityCreate), change).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_Roles_AreCheckedAgainstTheNewAccountType()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var authorizer = CreateAuthorizer();

            authorizer.GetRefusals(principal, new UserAccessChange { IsNew = true, NewUserType = "Customer", AddedRoles = ["Operator"] }).Should().BeEmpty();
            authorizer.GetRefusals(principal, new UserAccessChange { IsNew = true, NewUserType = "Manager", AddedRoles = ["Operator"] }).Should().ContainSingle();
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void AdministratorFlagChange_WithoutPermission_IsRefused(bool stored, bool requested)
        {
            var change = new UserAccessChange { StoredIsAdministrator = stored, NewIsAdministrator = requested };

            var refusals = CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityUpdate), change);

            refusals.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void AdministratorAccount_AnyChange_NeedsPermission()
        {
            var change = new UserAccessChange { StoredIsAdministrator = true, NewIsAdministrator = true };

            var authorizer = CreateAuthorizer();

            authorizer.GetRefusals(Principal(Permissions.SecurityUpdate), change).Should().ContainSingle();
            authorizer.GetRefusals(Principal(Permissions.SecurityUpdateAdministrator), change).Should().BeEmpty();
        }

        [Fact]
        public void NewAdministrator_WithoutPermission_IsRefused()
        {
            var change = new UserAccessChange { IsNew = true, NewIsAdministrator = true };

            CreateAuthorizer().GetRefusals(Principal(Permissions.SecurityCreate), change).Should().ContainSingle();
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

            CreateAuthorizer().GetRefusals(Administrator(), change).Should().BeEmpty();
        }

        [Theory]
        [InlineData(Permissions.SecurityRolesCreate, Permissions.SecurityRolesCreate, true)]
        [InlineData(Permissions.SecurityRolesUpdate, Permissions.SecurityRolesUpdate, true)]
        [InlineData(Permissions.SecurityRolesUpdate, Permissions.SecurityUpdate, false)]
        [InlineData(Permissions.SecurityRolesCreate, Permissions.SecurityCreate, false)]
        [InlineData(Permissions.SecurityRolesDelete, Permissions.SecurityDelete, false)]
        public void CanManageRoles(string required, string held, bool expected)
        {
            CreateAuthorizer().CanManageRoles(Principal(held), required).Should().Be(expected);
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
