using System;
using System.Linq;
using System.Net;

namespace VirtoCommerce.Platform.Web.Security;

/// <summary>
/// The proxies whose forwarded headers (X-Forwarded-For, X-Forwarded-Proto, X-Forwarded-Host) are applied when
/// ASPNETCORE_FORWARDEDHEADERS_ENABLED is true. Bound to the <c>ForwardedHeaders</c> configuration section.
/// When both lists are empty (the default), forwarded headers are applied from any address.
/// </summary>
public class ForwardedHeadersTrustOptions
{
    public const string SectionName = "ForwardedHeaders";

    /// <summary>
    /// IP addresses of the trusted proxies, for example "10.0.0.4".
    /// </summary>
    public string[] KnownProxies { get; set; } = [];

    /// <summary>
    /// Networks of the trusted proxies in CIDR notation, for example "10.0.0.0/16".
    /// </summary>
    public string[] KnownIPNetworks { get; set; } = [];

    public bool HasTrustedProxies => GetValues(KnownProxies).Length > 0 || GetValues(KnownIPNetworks).Length > 0;

    public bool IsValid()
    {
        return GetValues(KnownProxies).All(x => IPAddress.TryParse(x, out _)) &&
               GetValues(KnownIPNetworks).All(x => IPNetwork.TryParse(x, out _));
    }

    public IPAddress[] GetKnownProxies()
    {
        return GetValues(KnownProxies).Select(IPAddress.Parse).ToArray();
    }

    public IPNetwork[] GetKnownIPNetworks()
    {
        return GetValues(KnownIPNetworks).Select(x => IPNetwork.Parse(x)).ToArray();
    }

    private static string[] GetValues(string[] values)
    {
        return (values ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToArray();
    }
}
