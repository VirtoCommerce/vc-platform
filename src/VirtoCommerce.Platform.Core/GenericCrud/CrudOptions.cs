namespace VirtoCommerce.Platform.Core.GenericCrud;

public class CrudOptions
{
    /// <summary>
    /// The maximum skip + take that API clients can request in a search (REST and xAPI).
    /// Search calls made by server code are not limited. <see cref="int.MaxValue"/> means no limit.
    /// </summary>
    public int MaxResultWindow { get; set; } = int.MaxValue;

    /// <summary>
    /// Also apply <see cref="MaxResultWindow"/> to search calls made by server code.
    /// Off by default: modules that read complete sets with a large take fail when it is on.
    /// </summary>
    public bool EnforceResultWindowInServices { get; set; }

    /// <summary>
    /// Returns true when skip + take does not exceed <see cref="MaxResultWindow"/>.
    /// </summary>
    public bool IsWithinResultWindow(int skip, int take)
    {
        return MaxResultWindow == int.MaxValue || (long)skip + take <= MaxResultWindow;
    }
}
