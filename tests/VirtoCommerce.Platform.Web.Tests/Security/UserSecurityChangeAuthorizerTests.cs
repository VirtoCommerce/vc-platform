using System.Collections.Generic;
using System.Security.Claims;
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
    public class UserSecurityChangeAuthorizerTests
    {
        private static UserSecurityChangeAuthorizer CreateAuthorizer()
        {
            return new UserSecurityChangeAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions()));
        }

        private static UserSecurityChange RolesChange(string accountType, IList<Role> added, IList<Role> removed = null)
        {
            return new UserSecurityChange
            {
                StoredAccountType = accountType,
                NewAccountType = accountType,
                AddedRoles = added,
                RemovedRoles = removed ?? [],
            };
        }

        private static UserSecurityChange NewUser(string accountType, params Role[] roles)
        {
            return new UserSecurityChange { IsUserCreation = true, NewAccountType = accountType, DefaultAccountType = "Customer", AddedRoles = roles };
        }

        [Fact]
        public void NoChange_NeedsNoPermission()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), RolesChange("Manager", []));

            denials.Should().BeEmpty();
        }

        [Fact]
        public void RolesChange_WithoutPermission_IsRefused()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), RolesChange("Manager", Roles("Operator")));

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void RolesChange_UnscopedPermission_AllowsAnyRoleAndAccountType()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), RolesChange("Manager", Roles("Store admin"), Roles("Operator")));

            denials.Should().BeEmpty();
        }

        [Theory]
        [InlineData("Operator", true)]
        [InlineData("operator", true)]
        [InlineData("Store admin", false)]
        public void RolesChange_RoleScope_AllowsOnlyListedRoles(string role, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(RoleScope), "Catalog viewer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange("Manager", Roles(role)));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_RoleScope_AlsoLimitsRemoval()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange("Manager", Roles("Operator"), Roles("Store admin")));

            denials.Should().ContainSingle().Which.Should().Contain("Store admin");
        }

        [Theory]
        [InlineData("Customer", true)]
        [InlineData(null, true)]
        [InlineData("Manager", false)]
        public void RolesChange_AccountTypeScope_AllowsOnlyListedAccountTypes(string accountType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange(accountType, Roles("Operator")));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Theory]
        [InlineData("Operator", "Customer", true)]
        [InlineData("Operator", "Manager", false)]
        [InlineData("Store admin", "Customer", false)]
        public void RolesChange_RoleAndAccountTypeScopes_MustBothMatch(string role, string accountType, bool allowed)
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, RolesChange(accountType, Roles(role)));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void RolesChange_OneRoleOfThePrincipalMustAllowARole_ScopesAreNotCombined()
        {
            var principal = Principal(
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")),
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Catalog viewer"), (nameof(AccountTypeScope), "Manager")));

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(principal, RolesChange("Manager", Roles("Catalog viewer"))).Should().BeEmpty();
            authorizer.GetDenialReasons(principal, RolesChange("Manager", Roles("Operator"))).Should().ContainSingle();
        }

        [Fact]
        public void RolesChange_WithAccountTypeChange_BothTypesMustBeInScope_AndTheMessageSaysSo()
        {
            var principal = Principal(
                Permissions.SecurityUpdateAccountType,
                Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var change = new UserSecurityChange
            {
                StoredAccountType = "Customer",
                NewAccountType = "Manager",
                AddedRoles = Roles("Operator"),
            };

            CreateAuthorizer().GetDenialReasons(principal, change).Should().ContainSingle()
                .Which.Should().Contain("'Operator'").And.Contain("changes from Customer to Manager").And.Contain("both account types");
        }

        // Review 4: the roles a user keeps must be allowed for its new account type
        [Fact]
        public void AccountTypeChange_KeptRoleNotAllowedForTheNewType_IsRefused()
        {
            var principal = Principal(
                Permissions.SecurityUpdateAccountType,
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Manager role"), (nameof(AccountTypeScope), "Manager")),
                Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Customer role"), (nameof(AccountTypeScope), "Customer")));

            var change = new UserSecurityChange { StoredAccountType = "Manager", NewAccountType = "Customer", KeptRoles = Roles("Manager role") };

            CreateAuthorizer().GetDenialReasons(principal, change).Should().ContainSingle()
                .Which.Should().Contain("'Manager role'").And.Contain("changes from Manager to Customer");
        }

        [Fact]
        public void AccountTypeChange_KeptRoleAllowedForBothTypes_IsAllowed()
        {
            var principal = Principal(
                Permissions.SecurityUpdateAccountType,
                Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Manager"), (nameof(AccountTypeScope), "Customer")));

            var change = new UserSecurityChange { StoredAccountType = "Manager", NewAccountType = "Customer", KeptRoles = Roles("Manager role") };

            CreateAuthorizer().GetDenialReasons(principal, change).Should().BeEmpty();
        }

        [Fact]
        public void KeptRoles_WithoutAccountTypeChange_AreNotChecked()
        {
            var change = new UserSecurityChange { StoredAccountType = "Manager", NewAccountType = "manager", KeptRoles = Roles("Store admin") };

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), change).Should().BeEmpty();
        }

        // QA: a support user with unscoped update:role gave itself a role carrying update:administrator
        [Fact]
        public void RolesChange_RoleWithAPermissionThePrincipalLacks_IsRefused()
        {
            var keeper = Role("Admin keeper", Permission(Permissions.SecurityUpdate), Permission(Permissions.SecurityUpdateAdministrator));

            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate, Permissions.SecurityUpdateRole), RolesChange("Customer", [keeper]));

            denials.Should().ContainSingle().Which.Should().Contain("'Admin keeper'").And.Contain(Permissions.SecurityUpdateAdministrator)
                .And.NotContain(Permissions.SecurityUpdate + ",");
        }

        [Fact]
        public void RolesChange_RemovingARoleWithAPermissionThePrincipalLacks_IsRefused()
        {
            var editor = Role("Role editor", Permission(Permissions.SecurityRolesUpdate));

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), RolesChange("Customer", [], [editor]))
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityRolesUpdate);
        }

        [Fact]
        public void RolesChange_RoleWithPermissionsThePrincipalHas_IsAllowed()
        {
            var support = Role("Support", Permission(Permissions.SecurityUpdate), Permission(Permissions.SecurityGenerateToken), Permission("order:read"));

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate, Permissions.SecurityGenerateToken, Permissions.SecurityUpdateRole), RolesChange("Customer", [support]))
                .Should().BeEmpty("permissions outside user management are not compared");
        }

        [Fact]
        public void RolesChange_RoleWithAWiderUpdateRole_IsRefused()
        {
            // The principal may assign Operator to customers; the role may assign any role to anyone
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Support"), (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));
            var wide = Role("Support", Permission(Permissions.SecurityUpdateRole));

            CreateAuthorizer().GetDenialReasons(principal, RolesChange("Customer", [wide]))
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
        }

        [Fact]
        public void RolesChange_RoleWithANarrowerOrEqualUpdateRole_IsAllowed()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Support"), (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));
            var narrower = Role("Support", Permission(Permissions.SecurityUpdateRole, (nameof(RoleScope), "operator"), (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, RolesChange("Customer", [narrower])).Should().BeEmpty();
        }

        [Fact]
        public void RolesChange_ScopedRolePermission_IsNotCoveredByAScopeOfAnotherType()
        {
            // The role limits update:role by account type only, so it allows every role for customers
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Support")));
            var role = Role("Support", Permission(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, RolesChange("Customer", [role])).Should().ContainSingle();
        }

        [Fact]
        public void GetRoleDenialReasons_OneRole_SameRulesAsAChange()
        {
            var authorizer = CreateAuthorizer();
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            authorizer.GetRoleDenialReasons(principal, Role("operator"), "Customer", "Customer").Should().BeEmpty();
            authorizer.GetRoleDenialReasons(principal, Role("Operator"), "Customer", "Manager").Should().ContainSingle().Which.Should().Contain("changes from Customer to Manager");
            authorizer.GetRoleDenialReasons(principal, Role("Operator", Permission(Permissions.SecurityUpdateAdministrator)), "Customer", "Customer")
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
            authorizer.GetRoleDenialReasons(Principal(Permissions.SecurityUpdate), Role("Operator"), null, null)
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
            authorizer.GetRoleDenialReasons(Administrator(), Role("Anything", Permission(Permissions.SecurityUpdateAdministrator)), "Customer", "Manager").Should().BeEmpty();
        }

        // Documented behaviour: update:role limited to other account types does not allow the default one; without
        // update:role at all, the default account type is allowed
        [Fact]
        public void NewUser_UpdateRoleForOtherAccountTypesOnly_DoesNotAllowTheDefaultOne()
        {
            var principal = Principal(Permissions.SecurityCreate, Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Manager")));

            CreateAuthorizer().GetDenialReasons(principal, NewUser("Customer")).Should().ContainSingle();
        }

        // QA round 2, N-1: a role editor gave its own role update:administrator, then made itself an administrator
        [Fact]
        public void RolePermissionsChange_AddingAUserManagementPermissionTheEditorLacks_IsRefused()
        {
            var editor = Principal(Permissions.SecurityRolesUpdate);
            var stored = Role("Role editor", Permission(Permissions.SecurityRolesUpdate));
            var changed = Role("Role editor", Permission(Permissions.SecurityRolesUpdate), Permission(Permissions.SecurityUpdateAdministrator), Permission(Permissions.SecurityUpdate));

            CreateAuthorizer().GetRolePermissionsChangeDenialReasons(editor, stored, changed)
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator).And.Contain(Permissions.SecurityUpdate);
        }

        // VCST-7360 review: the sign-in permissions split from security:update are guarded like it
        [Theory]
        [InlineData(Permissions.SecurityUpdateSignInMethods)]
        [InlineData(Permissions.SecurityUpdateSignInKeys)]
        [InlineData(Permissions.SecurityUpdatePassword)]
        [InlineData(Permissions.SecurityUpdateEmail)]
        public void RolePermissionsChange_AddingASignInPermissionTheEditorLacks_IsRefused(string permission)
        {
            var editor = Principal(Permissions.SecurityRolesUpdate);
            var stored = Role("Role editor", Permission(Permissions.SecurityRolesUpdate));
            var changed = Role("Role editor", Permission(Permissions.SecurityRolesUpdate), Permission(permission));

            CreateAuthorizer().GetRolePermissionsChangeDenialReasons(editor, stored, changed)
                .Should().ContainSingle().Which.Should().Contain(permission);
        }

        [Fact]
        public void RolePermissionsChange_WideningAnAccountTypeScopedPasswordPermission_IsRefused()
        {
            var editor = Principal(Permissions.SecurityRolesUpdate, Scoped(Permissions.SecurityUpdatePassword, (nameof(AccountTypeScope), "Customer")));
            var stored = Role("Support", Permission(Permissions.SecurityUpdatePassword, (nameof(AccountTypeScope), "Customer")));

            var authorizer = CreateAuthorizer();
            authorizer.GetRolePermissionsChangeDenialReasons(editor, stored, Role("Support", Permission(Permissions.SecurityUpdatePassword)))
                .Should().ContainSingle();
            authorizer.GetRolePermissionsChangeDenialReasons(editor, null, Role("New", Permission(Permissions.SecurityUpdatePassword, (nameof(AccountTypeScope), "Customer"))))
                .Should().BeEmpty();
        }

        [Fact]
        public void RolesChange_RoleWithASignInPermissionThePrincipalLacks_IsRefused()
        {
            var support = Role("Support", Permission(Permissions.SecurityUpdatePassword));

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateRole), RolesChange("Customer", [support]))
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdatePassword);
        }

        // Review 4: PUT roles without permissions keeps the stored ones, so it changes none
        [Fact]
        public void RolePermissionsChange_PermissionsNull_IsNoChange()
        {
            var editor = Principal(Permissions.SecurityRolesUpdate);
            var stored = Role("Support", Permission(Permissions.SecurityUpdateAdministrator));

            CreateAuthorizer().GetRolePermissionsChangeDenialReasons(editor, stored, new Role { Name = "Support", Permissions = null })
                .Should().BeEmpty();
        }

        [Fact]
        public void RolePermissionsChange_OtherPermissionsAndOwnUserManagementPermissions_AreAllowed()
        {
            var editor = Principal(Permissions.SecurityRolesUpdate, Permissions.SecurityUpdate);
            var stored = Role("Support", Permission("order:read"));
            var changed = Role("Support", Permission("order:read"), Permission("order:update"), Permission(Permissions.SecurityUpdate));

            CreateAuthorizer().GetRolePermissionsChangeDenialReasons(editor, stored, changed).Should().BeEmpty();
        }

        [Fact]
        public void RolePermissionsChange_RemovingOrRescopingAPermissionTheEditorLacks_IsRefused()
        {
            var editor = Principal(Permissions.SecurityRolesUpdate);
            var stored = Role("Support", Permission(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            var authorizer = CreateAuthorizer();
            authorizer.GetRolePermissionsChangeDenialReasons(editor, stored, Role("Support")).Should().ContainSingle();
            authorizer.GetRolePermissionsChangeDenialReasons(editor, stored, Role("Support", Permission(Permissions.SecurityUpdateRole)))
                .Should().ContainSingle("widening the scope is a change too");
            authorizer.GetRolePermissionsChangeDenialReasons(editor, stored, Role("Support", Permission(Permissions.SecurityUpdateRole, (nameof(RoleScope), "operator"))))
                .Should().BeEmpty("the same scope in another case is no change");
        }

        [Fact]
        public void RolePermissionsChange_NewRole_ChecksAllItsUserManagementPermissions()
        {
            var editor = Principal(Permissions.SecurityRolesCreate, Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));
            var authorizer = CreateAuthorizer();

            authorizer.GetRolePermissionsChangeDenialReasons(editor, null, Role("New", Permission(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")))).Should().BeEmpty();
            authorizer.GetRolePermissionsChangeDenialReasons(editor, null, Role("New", Permission(Permissions.SecurityUpdateRole))).Should().ContainSingle();
            authorizer.GetRolePermissionsChangeDenialReasons(Administrator(), null, Role("New", Permission(Permissions.SecurityUpdateAdministrator))).Should().BeEmpty();
        }

        // QA round 2, question: the account type Administrator is guarded like the administrator flag
        [Theory]
        [InlineData("Customer", "Administrator")]
        [InlineData("Administrator", "Manager")]
        public void AdministratorAccountType_GivingOrTaking_NeedsUpdateAdministrator(string stored, string requested)
        {
            var change = new UserSecurityChange { StoredAccountType = stored, NewAccountType = requested };
            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateAccountType), change)
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateAccountType, Permissions.SecurityUpdateAdministrator), change).Should().BeEmpty();
        }

        [Fact]
        public void AdministratorAccountType_NewUser_NeedsUpdateAdministrator()
        {
            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate, Permissions.SecurityUpdateAccountType), NewUser("Administrator"))
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        // Review: a principal limited by limited_permissions has only the listed permissions, as the platform's
        // permission authorization handler grants them, whatever its roles give
        [Fact]
        public void LimitedPermissions_RolePermissionsOutsideTheList_DoNotCount()
        {
            var authorizer = CreateAuthorizer();
            var change = RolesChange("Customer", Roles("Operator"));

            authorizer.GetDenialReasons(LimitedPrincipal([Permissions.SecurityUpdate], Permissions.SecurityUpdate, Permissions.SecurityUpdateRole), change)
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateRole);
            authorizer.GetDenialReasons(LimitedPrincipal([Permissions.SecurityUpdate, Permissions.SecurityUpdateRole], Permissions.SecurityUpdate, Permissions.SecurityUpdateRole), change)
                .Should().BeEmpty();
        }

        [Fact]
        public void LimitedPermissions_AnAdministratorIsLimitedToo()
        {
            var limitedAdministrator = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("role", PlatformConstants.Security.SystemRoles.Administrator),
                new Claim(PlatformConstants.Security.Claims.LimitedPermissionsClaimType, Permissions.SecurityUpdate),
            ], "test", "name", "role"));

            CreateAuthorizer().GetDenialReasons(limitedAdministrator, new UserSecurityChange { StoredIsAdministrator = false, NewIsAdministrator = true })
                .Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        // Review: a stored role named like a system role gives its permissions to its holders, so it is checked like others
        [Fact]
        public void RolesChange_RoleNamedLikeASystemRole_IsCheckedLikeOthers()
        {
            var principal = Principal(Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            CreateAuthorizer().GetDenialReasons(principal, RolesChange("Customer", Roles(PlatformConstants.Security.SystemRoles.Administrator)))
                .Should().ContainSingle().Which.Should().Contain(PlatformConstants.Security.SystemRoles.Administrator);
        }

        [Fact]
        public void AccountTypeChange_WithoutPermission_IsRefused()
        {
            var change = new UserSecurityChange { StoredAccountType = "Customer", NewAccountType = "Manager" };

            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), change);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAccountType);
        }

        [Fact]
        public void AccountTypeChange_WithPermission_IsAllowed()
        {
            var change = new UserSecurityChange { StoredAccountType = "Customer", NewAccountType = "Manager" };

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateAccountType), change).Should().BeEmpty();
        }

        [Fact]
        public void AccountType_EmptyIsCustomer()
        {
            var change = new UserSecurityChange { StoredAccountType = null, NewAccountType = "Customer" };

            CreateAuthorizer().GetDenialReasons(Principal(), change).Should().BeEmpty();
        }

        // QA: a user with platform:security:create alone created users of any account type
        [Theory]
        [InlineData("Customer", true)]
        [InlineData("customer", true)]
        [InlineData("Manager", false)]
        public void NewUser_WithoutAccountTypeOrRolePermissions_GetsOnlyTheDefaultAccountType(string accountType, bool allowed)
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate), NewUser(accountType));

            denials.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void NewUser_DefaultAccountTypeComesFromTheChange()
        {
            var change = NewUser("Manager");
            change.DefaultAccountType = "Manager";

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate), change).Should().BeEmpty();
        }

        [Theory]
        [InlineData("Customer", true)]
        [InlineData("Manager", false)]
        public void NewUser_AccountTypeMustBeInTheUpdateRoleScope(string accountType, bool allowed)
        {
            var principal = Principal(Permissions.SecurityCreate, Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator"), (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, NewUser(accountType)).Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public void NewUser_UpdateRoleWithoutAccountTypeScope_AllowsAnyAccountType()
        {
            var principal = Principal(Permissions.SecurityCreate, Scoped(Permissions.SecurityUpdateRole, (nameof(RoleScope), "Operator")));

            CreateAuthorizer().GetDenialReasons(principal, NewUser("Manager")).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_AccountTypePermission_AllowsAnyAccountType()
        {
            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate, Permissions.SecurityUpdateAccountType), NewUser("Manager")).Should().BeEmpty();
        }

        [Fact]
        public void NewUser_Roles_AreCheckedAgainstTheNewAccountType()
        {
            var principal = Principal(Permissions.SecurityUpdateAccountType, Scoped(Permissions.SecurityUpdateRole, (nameof(AccountTypeScope), "Customer")));

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(principal, NewUser("Customer", Roles("Operator"))).Should().BeEmpty();
            authorizer.GetDenialReasons(principal, NewUser("Manager", Roles("Operator"))).Should().ContainSingle();
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void AdministratorFlagChange_WithoutPermission_IsRefused(bool stored, bool requested)
        {
            var change = new UserSecurityChange { StoredIsAdministrator = stored, NewIsAdministrator = requested };

            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), change);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void AdministratorAccount_AnyChange_NeedsPermission()
        {
            var change = new UserSecurityChange { StoredIsAdministrator = true, NewIsAdministrator = true };

            var authorizer = CreateAuthorizer();

            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdate), change).Should().ContainSingle();
            authorizer.GetDenialReasons(Principal(Permissions.SecurityUpdateAdministrator), change).Should().BeEmpty();
        }

        [Fact]
        public void NewAdministrator_WithoutPermission_IsRefused()
        {
            var change = NewUser("Customer");
            change.NewIsAdministrator = true;

            CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityCreate), change).Should().ContainSingle();
        }

        [Fact]
        public void Administrator_IsNotChecked()
        {
            var change = new UserSecurityChange
            {
                StoredIsAdministrator = true,
                NewIsAdministrator = false,
                StoredAccountType = "Customer",
                NewAccountType = "Manager",
                AddedRoles = [Role("Anything", Permission(Permissions.SecurityUpdateAdministrator))],
            };

            CreateAuthorizer().GetDenialReasons(Administrator(), change).Should().BeEmpty();
        }
    }
}
