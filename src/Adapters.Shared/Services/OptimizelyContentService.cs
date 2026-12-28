using DavidHome.RssFeed.Optimizely.Contracts;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Web.Routing;
using DavidHome.RssFeed.Optimizely.Models;

namespace DavidHome.RssFeed.Optimizely.Services;

public class OptimizelyContentService : IOptimizelyContentService
{
    private readonly IUrlResolver _urlResolver;
    private readonly CategoryRepository _categories;
    private readonly IContentLanguageAccessor _contentLanguageAccessor;
    private readonly IOptimizelyContentAreaService _optimizelyContentAreaService;

    public OptimizelyContentService(IContentLanguageAccessor contentLanguageAccessor, IOptimizelyContentAreaService optimizelyContentAreaService, IUrlResolver urlResolver, CategoryRepository categories)
    {
        _urlResolver = urlResolver;
        _categories = categories;
        _contentLanguageAccessor = contentLanguageAccessor;
        _optimizelyContentAreaService = optimizelyContentAreaService;
    }

    public string? GetContentHtml(object? model, string contentPropertyName, IEnumerable<KeyValuePair<string, object?>>? routeValues = null)
    {
        var content = model as IContent;
        var contentLanguage = content is ILocale locale ? locale.Language : null;
        var originalLanguage = _contentLanguageAccessor.Language;

        if (contentLanguage != null)
        {
            _contentLanguageAccessor.Language = contentLanguage;
        }

        try
        {
            var contentArea = content?.Property[contentPropertyName]?.Value as ContentArea;
            return _optimizelyContentAreaService.RenderAsString(contentArea, routeValues);
        }
        finally
        {
            _contentLanguageAccessor.Language = originalLanguage;
        }
    }

    public RssContentDetails? GetDetails(object? content)
    {
        if (content is not IContent native)
        {
            return null;
        }

        var categories = native is ICategorizable { Category: { } categoryIds }
            ? categoryIds.Select(id => _categories.Get(id)?.Name).OfType<string>().ToArray() : [];
        return new(native.ContentGuid.ToString("N"), native.Name, _urlResolver.GetUrl(native),
            (native as IVersionable)?.StartPublish, categories);
    }

    public string? GetFeedUrl(string feedId) => _urlResolver.GetPartialRoutedUrl(new RssFeedRoutedData { FeedId = feedId });
}
