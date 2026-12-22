using System;
using System.Collections.Generic;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using VirtoCommerce.Platform.Core.Common;
using VirtoCommerce.Platform.Core.GenericCrud;
using VirtoCommerce.Platform.Web.Filters;
using Xunit;

namespace VirtoCommerce.Platform.Web.Tests.Filters;

public class SearchResultWindowFilterTests
{
    private const int MaxResultWindow = 10000;

    private sealed class TestCriteria : SearchCriteriaBase;

    [Theory]
    [InlineData(0, 20)]
    [InlineData(9980, 20)]
    [InlineData(0, MaxResultWindow)]
    [InlineData(0, 0)]
    public void CriteriaWithinTheWindow_RunsTheAction(int skip, int take)
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["criteria"] = new TestCriteria { Skip = skip, Take = take },
        });

        CreateFilter().OnActionExecuting(context);

        context.Result.Should().BeNull();
    }

    [Theory]
    [InlineData(0, int.MaxValue, 2147483647L)]
    [InlineData(9990, 20, 10010L)]
    [InlineData(0, MaxResultWindow + 1, 10001L)]
    // skip + take overflows int and must not slip through as a negative number
    [InlineData(1, int.MaxValue, 2147483648L)]
    [InlineData(int.MaxValue, int.MaxValue, 4294967294L)]
    public void CriteriaOverTheWindow_Returns400WithMessage(int skip, int take, long resultWindow)
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["criteria"] = new TestCriteria { Skip = skip, Take = take },
        });

        CreateFilter().OnActionExecuting(context);

        var result = context.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        result.Value.Should().BeEquivalentTo(new
        {
            message = $"Results window {resultWindow} exceeds maximum allowed value {MaxResultWindow}",
        });
    }

    [Theory]
    [InlineData(-5, 20, MaxResultWindow)]
    [InlineData(int.MinValue, 20, MaxResultWindow)]
    // Rejected with the default window too: the database refuses a negative offset
    [InlineData(-1, 20, int.MaxValue)]
    public void NegativeSkip_Returns400WithMessage(int skip, int take, int maxResultWindow)
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["criteria"] = new TestCriteria { Skip = skip, Take = take },
        });

        new SearchResultWindowFilter(new TestOptionsMonitor(new CrudOptions { MaxResultWindow = maxResultWindow })).OnActionExecuting(context);

        var result = context.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        result.Value.Should().BeEquivalentTo(new { message = $"Skip {skip} must not be negative" });
    }

    [Fact]
    public void NegativeTake_RunsTheAction()
    {
        // The filter does not change how search services treat a negative take
        var context = CreateContext(new Dictionary<string, object>
        {
            ["criteria"] = new TestCriteria { Take = -1 },
        });

        CreateFilter().OnActionExecuting(context);

        context.Result.Should().BeNull();
    }

    [Fact]
    public void CriteriaAmongOtherArguments_IsChecked()
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["storeId"] = "B2B-store",
            ["nothing"] = null,
            ["criteria"] = new TestCriteria { Take = int.MaxValue },
        });

        CreateFilter().OnActionExecuting(context);

        context.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public void ActionWithoutCriteria_RunsTheAction()
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["take"] = int.MaxValue,
        });

        CreateFilter().OnActionExecuting(context);

        context.Result.Should().BeNull();
    }

    [Theory]
    [InlineData(0, int.MaxValue)]
    // int.MaxValue means no limit, even when skip + take overflows int
    [InlineData(1, int.MaxValue)]
    public void DefaultWindow_AcceptsAnyCriteria(int skip, int take)
    {
        var context = CreateContext(new Dictionary<string, object>
        {
            ["criteria"] = new TestCriteria { Skip = skip, Take = take },
        });

        new SearchResultWindowFilter(new TestOptionsMonitor(new CrudOptions())).OnActionExecuting(context);

        context.Result.Should().BeNull();
    }

    [Fact]
    public void ChangedWindow_AppliesToTheNextRequest()
    {
        var options = new TestOptionsMonitor(new CrudOptions { MaxResultWindow = MaxResultWindow });
        var filter = new SearchResultWindowFilter(options);
        var criteria = new TestCriteria { Take = 20000 };

        var before = CreateContext(new Dictionary<string, object> { ["criteria"] = criteria });
        filter.OnActionExecuting(before);

        options.CurrentValue = new CrudOptions { MaxResultWindow = 50000 };
        var after = CreateContext(new Dictionary<string, object> { ["criteria"] = criteria });
        filter.OnActionExecuting(after);

        before.Result.Should().BeOfType<BadRequestObjectResult>();
        after.Result.Should().BeNull();
    }

    private static SearchResultWindowFilter CreateFilter()
    {
        return new SearchResultWindowFilter(new TestOptionsMonitor(new CrudOptions { MaxResultWindow = MaxResultWindow }));
    }

    private sealed class TestOptionsMonitor(CrudOptions currentValue) : IOptionsMonitor<CrudOptions>
    {
        public CrudOptions CurrentValue { get; set; } = currentValue;

        public CrudOptions Get(string name) => CurrentValue;

        public IDisposable OnChange(Action<CrudOptions, string> listener) => null;
    }

    private static ActionExecutingContext CreateContext(IDictionary<string, object> arguments)
    {
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());

        return new ActionExecutingContext(actionContext, [], arguments, controller: null);
    }
}
