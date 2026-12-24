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
    public class UserSignInMethodsAuthorizerTests
    {
        private const string SignInMethods = Permissions.SecurityUpdateSignInMethods;

        private static UserSignInMethodsAuthorizer CreateAuthorizer()
        {
            return new UserSignInMethodsAuthorizer(Options.Create(new MvcNewtonsoftJsonOptions()));
        }

        [Fact]
        public void Administrator_IsAllowedForAnyAccount()
        {
            CreateAuthorizer().GetDenialReasons(Administrator(), SignInMethods, "Manager", isAdministratorAccount: true).Should().BeEmpty();
        }

        [Fact]
        public void WithoutThePermission_IsDenied()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdate), SignInMethods, "Customer", isAdministratorAccount: false);

            denials.Should().ContainSingle().Which.Should().Contain(SignInMethods).And.Contain("required");
        }

        [Fact]
        public void UnscopedPermission_IsAllowedForAnyAccountType()
        {
            CreateAuthorizer().GetDenialReasons(Principal(SignInMethods), SignInMethods, "Manager", isAdministratorAccount: false).Should().BeEmpty();
        }

        [Fact]
        public void AccountTypeInScope_IsAllowedWhateverTheCase()
        {
            var principal = Principal(Scoped(SignInMethods, (nameof(AccountTypeScope), "Customer")));

            CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "customer", isAdministratorAccount: false).Should().BeEmpty();
        }

        [Fact]
        public void AccountTypeOutOfScope_IsDenied()
        {
            var principal = Principal(Scoped(SignInMethods, (nameof(AccountTypeScope), "Customer")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Manager", isAdministratorAccount: false);

            denials.Should().ContainSingle().Which.Should().Contain("account type Manager");
        }

        [Fact]
        public void AccountWithoutType_IsTreatedAsCustomer()
        {
            var principal = Principal(Scoped(SignInMethods, (nameof(AccountTypeScope), "Manager")));

            var denials = CreateAuthorizer().GetDenialReasons(principal, SignInMethods, accountType: null, isAdministratorAccount: false);

            denials.Should().ContainSingle().Which.Should().Contain("account type Customer");
        }

        [Fact]
        public void OneRoleAllowingTheAccountType_IsEnough()
        {
            // The permission as two roles give it: one limited to customers, the other to managers
            var principal = Principal(
                Scoped(SignInMethods, (nameof(AccountTypeScope), "Customer")),
                Scoped(SignInMethods, (nameof(AccountTypeScope), "Manager")));

            CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Manager", isAdministratorAccount: false).Should().BeEmpty();
        }

        [Fact]
        public void AdministratorAccount_WithoutUpdateAdministrator_IsDenied()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(SignInMethods), SignInMethods, "Manager", isAdministratorAccount: true);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }

        [Fact]
        public void AdministratorAccount_WithUpdateAdministrator_IsAllowed()
        {
            var principal = Principal(SignInMethods, Permissions.SecurityUpdateAdministrator);

            CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Manager", isAdministratorAccount: true).Should().BeEmpty();
        }

        [Fact]
        public void AdministratorAccount_WithUpdateAdministratorButWithoutThePermission_IsDenied()
        {
            var denials = CreateAuthorizer().GetDenialReasons(Principal(Permissions.SecurityUpdateAdministrator), SignInMethods, "Manager", isAdministratorAccount: true);

            denials.Should().ContainSingle().Which.Should().Contain(SignInMethods);
        }

        [Fact]
        public void LimitedIdentity_WithoutThePermissionAmongItsLimits_IsDenied()
        {
            // The roles give the permission, but the identity is limited to other permissions
            var principal = LimitedPrincipal([Permissions.SecurityQuery], SignInMethods);

            var denials = CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Customer", isAdministratorAccount: false);

            denials.Should().ContainSingle().Which.Should().Contain(SignInMethods);
        }

        [Fact]
        public void LimitedIdentity_WithThePermissionAmongItsLimits_IsAllowed()
        {
            var principal = LimitedPrincipal([SignInMethods], SignInMethods);

            CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Customer", isAdministratorAccount: false).Should().BeEmpty();
        }

        [Fact]
        public void LimitedAdministratorIdentity_IsCheckedLikeAnyOtherPrincipal()
        {
            // An administrator's identity limited to some permissions has only those
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim("role", PlatformConstants.Security.SystemRoles.Administrator),
                new Claim(PlatformConstants.Security.Claims.LimitedPermissionsClaimType, Permissions.SecurityQuery),
            ], "test", "name", "role"));

            var denials = CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Customer", isAdministratorAccount: false);

            denials.Should().ContainSingle().Which.Should().Contain(SignInMethods);
        }

        [Fact]
        public void LimitedIdentity_AdministratorAccountWithoutUpdateAdministratorAmongItsLimits_IsDenied()
        {
            var principal = LimitedPrincipal([SignInMethods], SignInMethods, Permissions.SecurityUpdateAdministrator);

            var denials = CreateAuthorizer().GetDenialReasons(principal, SignInMethods, "Manager", isAdministratorAccount: true);

            denials.Should().ContainSingle().Which.Should().Contain(Permissions.SecurityUpdateAdministrator);
        }
    }
}
