namespace VirtoCommerce.Platform.Web.Model.Security;

/// <summary>
/// An error of the API key endpoints: the RFC 9457 problem details members, sent as <c>application/problem+json</c>,
/// plus <see cref="Message"/>. A class of its own rather than a <c>ProblemDetails</c> subclass, whose extensions
/// dictionary Newtonsoft.Json would write as an extra <c>extensions</c> member.
/// </summary>
public class ApiKeyProblemDetails
{
    /// <summary>
    /// A URI reference that identifies the problem type.
    /// </summary>
    public string Type { get; set; }

    /// <summary>
    /// A short, human-readable summary of the problem type.
    /// </summary>
    public string Title { get; set; }

    /// <summary>
    /// The HTTP status code.
    /// </summary>
    public int Status { get; set; }

    /// <summary>
    /// A human-readable explanation specific to this occurrence of the problem.
    /// </summary>
    public string Detail { get; set; }

    /// <summary>
    /// The request path that produced the problem.
    /// </summary>
    public string Instance { get; set; }

    /// <summary>
    /// The same text as <see cref="Detail"/>, where the platform's other error responses and the admin UIs read it.
    /// </summary>
    public string Message { get; set; }
}
