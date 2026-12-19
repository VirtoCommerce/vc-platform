using System;
using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.Security;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace VirtoCommerce.Platform.Security.OpenIddict
{
    public static class SecurityErrorDescriber
    {
        public static TokenResponse LoginFailed() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(LoginFailed).ToSnakeCase(),
            ErrorDescription = "Login attempt failed. Please check your credentials."
        };

        public static TokenResponse GetLockoutError(ApplicationUser user)
        {
            return user.LockoutEnd == DateTime.MaxValue.ToUniversalTime()
                ? UserIsLockedOut()
                : UserIsTemporaryLockedOut();
        }

        public static TokenResponse MissingParameters(IEnumerable<string> parameters)
        {
            return new TokenResponse
            {
                Error = Errors.InvalidRequest,
                Code = nameof(MissingParameters).ToSnakeCase(),
                ErrorDescription = $"Missing required parameters: {string.Join(", ", parameters)}.",
            };
        }

        public static TokenResponse UserIsLockedOut() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(UserIsLockedOut).ToSnakeCase(),
            ErrorDescription = "Your account has been locked. Please contact support for assistance."
        };

        public static TokenResponse UserIsTemporaryLockedOut() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(UserIsTemporaryLockedOut).ToSnakeCase(),
            ErrorDescription = "Your account has been temporarily locked. Please try again after some time."
        };

        public static TokenResponse PasswordExpired() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(PasswordExpired).ToSnakeCase(),
            ErrorDescription = "Your password has been expired and must be changed.",
        };

        public static TokenResponse PasswordLoginDisabled() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(PasswordLoginDisabled).ToSnakeCase(),
            ErrorDescription = "The username/password login is disabled."
        };

        public static TokenResponse SignInMethodDisabled() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(SignInMethodDisabled).ToSnakeCase(),
            ErrorDescription = "The sign-in method is disabled for the user."
        };

        public static TokenResponse TokenInvalid() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(TokenInvalid).ToSnakeCase(),
            ErrorDescription = "The token is no longer valid."
        };

        public static TokenResponse SignInNotAllowed() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(SignInNotAllowed).ToSnakeCase(),
            ErrorDescription = "The user is no longer allowed to sign in."
        };

        public static TokenResponse TwoFactorUnavailable() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(TwoFactorUnavailable).ToSnakeCase(),
            ErrorDescription = "The user requires two-factor authentication, but no two-factor sign-in is available."
        };

        public static TokenResponse InvalidClient() => new()
        {
            Error = Errors.InvalidClient,
            Code = nameof(InvalidClient).ToSnakeCase(),
            ErrorDescription = "The client application was not found in the database."
        };

        public static TokenResponse InvalidTarget() => new()
        {
            Error = Errors.InvalidTarget,
            Code = nameof(InvalidTarget).ToSnakeCase(),
            ErrorDescription = "The requested resource was not granted by the original authorization.",
        };

        public static TokenResponse ResourceNotAllowed() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(ResourceNotAllowed).ToSnakeCase(),
            ErrorDescription = "The client is no longer allowed to use the resource of this token.",
        };

        public static TokenResponse UnsupportedGrantType() => new()
        {
            Error = Errors.UnsupportedGrantType,
            Code = nameof(UnsupportedGrantType).ToSnakeCase(),
            ErrorDescription = "The specified grant type is not supported."
        };

        public static TokenResponse DuplicateEmailLoginAttempt() => new()
        {
            Error = Errors.InvalidGrant,
            Code = nameof(DuplicateEmailLoginAttempt).ToSnakeCase(),
            ErrorDescription = "Multiple accounts are associated with this email. Please use your username to login."
        };
    }
}
