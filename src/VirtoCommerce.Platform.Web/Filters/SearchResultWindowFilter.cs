using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.GenericCrud;

namespace VirtoCommerce.Platform.Web.Filters;

/// <summary>
/// Returns 400 when a search criteria argument has a negative skip
/// or skip + take exceeds <see cref="CrudOptions.MaxResultWindow"/>.
/// </summary>
public class SearchResultWindowFilter(IOptionsMonitor<CrudOptions> crudOptions) : IActionFilter
{
    private readonly IOptionsMonitor<CrudOptions> _crudOptions = crudOptions;

    public virtual void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is not SearchCriteriaBase criteria)
            {
                continue;
            }

            var message = Validate(criteria, _crudOptions.CurrentValue);

            if (message != null)
            {
                context.Result = new BadRequestObjectResult(new { message });
                return;
            }
        }
    }

    public virtual void OnActionExecuted(ActionExecutedContext context)
    {
        // Nothing to do after the action
    }

    /// <summary>
    /// Returns the error message, or null when the criteria are valid.
    /// </summary>
    protected virtual string Validate(SearchCriteriaBase criteria, CrudOptions crudOptions)
    {
        if (criteria.Skip < 0)
        {
            return $"Skip {criteria.Skip} must not be negative";
        }

        if (!crudOptions.IsWithinResultWindow(criteria.Skip, criteria.Take))
        {
            var resultWindow = (long)criteria.Skip + criteria.Take;
            return $"Results window {resultWindow} exceeds maximum allowed value {crudOptions.MaxResultWindow}";
        }

        return null;
    }
}
