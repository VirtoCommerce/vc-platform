using System.Collections.Generic;

namespace VirtoCommerce.Platform.Core;

/// <summary>
/// The installed admin UIs and the one that owns the site root (<c>VirtoCommerce:PlatformUI:RootApp</c>).
/// </summary>
public interface IAdminUIAppService
{
    /// <summary>
    /// The installed admin UIs; changing what is returned doesn't change the platform's routing. While
    /// <c>VirtoCommerce:PlatformUI:Enable</c> is <c>false</c>, only the <see cref="Modularity.AdminUIHosting.Endpoint"/> ones:
    /// no page opens then, but the site's own routes keep answering under their <c>/apps/{appId}/</c>.
    /// </summary>
    IList<AdminUIApp> GetAdminUIs();

    /// <summary>
    /// The admin UI served at <c>/</c>, or null when the platform answers <c>/</c> with its own page: no admin UI is
    /// installed, <c>RootApp</c> is <c>none</c>, or <c>VirtoCommerce:PlatformUI:Enable</c> is <c>false</c>.
    /// </summary>
    AdminUIApp GetRootAdminUI();
}
