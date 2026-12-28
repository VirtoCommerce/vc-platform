using OpenIddict.Abstractions;

namespace VirtoCommerce.Platform.Security.OpenIddict;

/// <summary>
/// A grant type with which a person signs in anonymously, so a captcha can be asked for before the handler runs.
/// The operation is "sign-in:" and the grant type. The clients of the grant type must be able to show a captcha;
/// a handler without this interface is never checked.
/// </summary>
public interface IInteractiveGrantTypeHandler : IGrantTypeHandler
{
    /// <summary>
    /// The login or e-mail of the account the request signs in to: the same parameter the handler verifies,
    /// otherwise the attempts are counted for another account.
    /// </summary>
    string GetSignInSubject(OpenIddictRequest request);
}
