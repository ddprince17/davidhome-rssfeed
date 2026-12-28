using System.Text;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Helpers;
using EPiServer.Core;
using EPiServer.Web.Mvc.Html;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DavidHome.RssFeed.Optimizely.Services;

public class OptimizelyContentAreaService : IOptimizelyContentAreaService
{
    private readonly IHtmlHelper _htmlHelper;
    private readonly ContentAreaRenderer _contentAreaRenderer;
    private readonly IServiceProvider _serviceProvider;
    private readonly ITempDataProvider _tempDataProvider;

    public OptimizelyContentAreaService(IHtmlHelper htmlHelper, ContentAreaRenderer contentAreaRenderer, IServiceProvider serviceProvider, ITempDataProvider tempDataProvider)
    {
        _htmlHelper = htmlHelper;
        _contentAreaRenderer = contentAreaRenderer;
        _serviceProvider = serviceProvider;
        _tempDataProvider = tempDataProvider;
    }

    public virtual string? RenderAsString(object? model, IEnumerable<KeyValuePair<string, object?>>? routeValues = null)
    {
        using var scope = _serviceProvider.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var routeData = new RouteData();
        if (routeValues != null)
        {
            foreach (var (key, value) in routeValues)
            {
                routeData.Values.Add(key, value);
            }
        }
        http.Request.RouteValues = routeData.Values;

        var area = model as ContentArea;
        var action = new ActionContext(http, routeData, new ActionDescriptor());
        var view = new ContentAreaView(_htmlHelper, _contentAreaRenderer, area);
        var viewData = new ViewDataDictionary(_htmlHelper.MetadataProvider, action.ModelState) { Model = area };
        var tempData = new TempDataDictionary(http, _tempDataProvider);
        var options = scope.ServiceProvider.GetRequiredService<IOptions<MvcViewOptions>>().Value;
        var buffer = new StringBuilder();
        using var writer = new HtmlStringWriter(buffer);
        var context = new ViewContext(action, view, viewData, tempData, writer, options.HtmlHelperOptions);
        view.RenderAsync(context).GetAwaiter().GetResult();
        return buffer.ToString();
    }

    // MVC copies the parent view and its ViewData when a CMS block invokes a view component.
    private sealed class ContentAreaView(IHtmlHelper helper, ContentAreaRenderer renderer, ContentArea? area) : IView
    {
        public string Path => string.Empty;

        public Task RenderAsync(ViewContext context)
        {
            (helper as IViewContextAware)?.Contextualize(context);
            renderer.Render(helper, area);
            return Task.CompletedTask;
        }
    }
}
