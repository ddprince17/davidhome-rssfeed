using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Models.Extensions;
using DavidHome.RssFeed.Optimizely.Contracts;

namespace DavidHome.RssFeed.Optimizely.Services;

public class OptimizelyContentContainerProcessor : OptimizelyProcessorBase, IRssFeedContainerProcessor
{
    private readonly IOptimizelyContentService _contentService;

    public OptimizelyContentContainerProcessor(IOptimizelyContentService contentService) : base(contentService)
    {
        _contentService = contentService;
    }

    public Task<bool> IsValidFeedModel(IRssFeedSourceBase? feedModel)
    {
        return Task.FromResult(true);
    }

    public Task PreProcess(IRssFeedSourceBase? feedModel)
    {
        TransformSource(ref feedModel);

        var feedContainer = feedModel as IRssFeedContainer;
        ProcessCommonOptimizelyProperties(feedContainer);

        feedContainer?.RssInternalId = GetDetails(feedContainer)?.Id;

        return Task.CompletedTask;
    }

    public Task PostProcess(IRssFeedBase? feedModel, object? syndicationModel)
    {
        // ReSharper disable once SuspiciousTypeConversion.Global -> Intended. It is enforced during initialization.
        if (feedModel is not IContentRssFeed { Content: { } content } || syndicationModel is not SyndicationFeed syndicationFeed
            || _contentService.GetDetails(content) is not { } details)
        {
            return Task.CompletedTask;
        }

        var rssFeedBaseUrl = _contentService.GetFeedUrl(details.Id);

        if (Uri.TryCreate(rssFeedBaseUrl, UriKind.Absolute, out var feedUri) && feedUri.Scheme is "http" or "https")
        {
            syndicationFeed.BaseUri = feedUri;
        }

        return Task.CompletedTask;
    }

    public void TransformSource(ref IRssFeedSourceBase? feedModel)
    {
        feedModel = feedModel?.TransformToFeedContainer();
    }
}
