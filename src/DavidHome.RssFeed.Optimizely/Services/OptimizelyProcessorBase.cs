using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Contracts;

namespace DavidHome.RssFeed.Optimizely.Services;

public abstract class OptimizelyProcessorBase(IOptimizelyContentService contentService)
{
    protected RssContentDetails? GetDetails(IRssFeedBase? model) =>
        model is IContentRssFeed content ? contentService.GetDetails(content.Content) : null;

    protected void ProcessCommonOptimizelyProperties(IRssFeedBase? model)
    {
        if (model is null || GetDetails(model) is not { } details)
        {
            return;
        }

        if (Uri.TryCreate(details.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            model.RssAlternateLink = uri;
            model.RssId = uri.ToString();
        }
        if (string.IsNullOrEmpty(model.RssId))
        {
            model.RssId = details.Id;
        }

        model.RssTitle = details.Name;
    }
}
