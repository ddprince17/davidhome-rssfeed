using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Contracts.Extensions;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Models.Extensions;
using DavidHome.RssFeed.Optimizely.Models.Options;
using Microsoft.Extensions.Options;

namespace DavidHome.RssFeed.Optimizely.Services;

public class OptimizelyContentItemProcessor : OptimizelyProcessorBase, IRssFeedItemProcessor
{
    private readonly IOptionsMonitor<RssFeedOptimizelyOptions> _feedOptions;
    private readonly IOptimizelyContentService _optimizelyContentService;

    private RssFeedOptimizelyOptions DefaultFeedOptions => _feedOptions.CurrentValue;
    private RssFeedOptimizelyOptions ContainerFeedOptions(string? containerName) => _feedOptions.Get(containerName);

    public OptimizelyContentItemProcessor(IOptionsMonitor<RssFeedOptimizelyOptions> feedOptions, IOptimizelyContentService optimizelyContentService) : base(optimizelyContentService)
    {
        _feedOptions = feedOptions;
        _optimizelyContentService = optimizelyContentService;
    }

    public Task<bool> IsValidFeedModel(IRssFeedSourceBase? feedModel)
    {
        return Task.FromResult(true);
    }

    public Task PreProcess(IRssFeedSourceBase? feedModel)
    {
        TransformSource(ref feedModel);

        var rssFeedItem = feedModel as IRssFeedItem;
        var content = (rssFeedItem as IContentRssFeed)?.Content;

        ProcessCommonOptimizelyProperties(rssFeedItem);
        AddItemCategories(rssFeedItem, content);
        SetFeedItemContent(rssFeedItem, content);
        // TODO: Will be completed in a later release.
        // rssFeedItem.Authors = CreateContentAuthors(content);

        return Task.CompletedTask;
    }

    public Task PostProcess(IRssFeedBase? feedModel, object? syndicationModel)
    {
        // ReSharper disable once SuspiciousTypeConversion.Global -> This is expected and enforced in the initialization.
        if (GetDetails(feedModel) is not { } details || syndicationModel is not SyndicationItem syndicationItem)
        {
            return Task.CompletedTask;
        }

        if (details.Published != null)
        {
            syndicationItem.PublishDate = details.Published.Value.ToUniversalTime();
        }

        return Task.CompletedTask;
    }

    private void AddItemCategories(IRssFeedItem? rssFeedItem, object? content)
    {
        var categories = (_optimizelyContentService.GetDetails(content)?.Categories ?? []).Select(name => new SyndicationCategory(name));

        // We're just making sure we aren't adding the same categories twice.
        // Optimizely seems to be keeping ignored properties with their values intact throughout the whole application lifecycle.
        rssFeedItem?.RssCategories ??= new List<SyndicationCategory?>();
        rssFeedItem?.RssCategories?.Clear();

        foreach (var category in categories)
        {
            rssFeedItem?.RssCategories?.Add(category);
        }
    }

    private void SetFeedItemContent(IRssFeedItem? rssFeedItem, object? content)
    {
        Type? containerType = null;

        if (rssFeedItem is IFeedItemContainerIdentifiable { ContainerType: not null } containerIdentifiable)
        {
            containerType = containerIdentifiable.ContainerType;
        }

        var contentPropertyName = ContainerFeedOptions(containerType?.Name).ContentAreaPropertyName ?? DefaultFeedOptions.ContentAreaPropertyName;

        if (string.IsNullOrEmpty(contentPropertyName))
        {
            return;
        }

        var contentHtml = _optimizelyContentService.GetContentHtml(content, contentPropertyName);
        var contentMaxLength = ContainerFeedOptions(containerType?.Name).ContentMaxLength ?? DefaultFeedOptions.ContentMaxLength ?? 1000000;

        rssFeedItem?.RssContent = new TextSyndicationContent(contentHtml.Ellipsis(contentMaxLength), TextSyndicationContentKind.Html);
    }
    public void TransformSource(ref IRssFeedSourceBase? feedModel)
    {
        feedModel = feedModel?.TransformToFeedItem();
    }
}
