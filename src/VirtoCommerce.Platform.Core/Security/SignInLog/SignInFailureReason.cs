namespace VirtoCommerce.Platform.Core.Security.SignInLog;

/// <summary>
/// Why a sign-in attempt failed. Only values reachable from an actual call site are defined —
/// do not add a reason that cannot occur.
/// </summary>
public static class SignInFailureReason
{
    public const string UserNotFound = "UserNotFound";
    public const string InvalidPassword = "InvalidPassword";
    public const string MissingParameter = "MissingParameter";
    public const string LockedOut = "LockedOut";
    public const string NotAllowed = "NotAllowed";
    public const string RequiresTwoFactor = "RequiresTwoFactor";
    public const string TwoFactorUnavailable = "TwoFactorUnavailable";
    public const string PasswordLoginDisabled = "PasswordLoginDisabled";
    public const string SignInMethodDisabled = "SignInMethodDisabled";
    public const string SignInMethodDisabledByDefault = "SignInMethodDisabledByDefault";
    public const string DuplicateEmail = "DuplicateEmail";
    public const string Forbidden = "Forbidden";
    public const string Unknown = "Unknown";
}
