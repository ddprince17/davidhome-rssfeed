using System.Runtime.CompilerServices;
using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Services;

public class RssFeedBuilder : IRssFeedBuilder
{
    private readonly IEnumerable<IRssFeedDiscoveryService> _rssFeedDiscoveryServices;
    private readonly IEnumerable<IRssFeedItemProcessor> _rssFeedItemProcessors;
    private readonly IEnumerable<IRssFeedContainerProcessor> _rssFeedContainerProcessors;
    private readonly ILogger<RssFeedBuilder> _logger;

    public RssFeedBuilder(IEnumerable<IRssFeedDiscoveryService> rssFeedDiscoveryServices, IEnumerable<IRssFeedItemProcessor> rssFeedItemProcessors,
        IEnumerable<IRssFeedContainerProcessor> rssFeedContainerProcessors, ILogger<RssFeedBuilder> logger)
    {
        _rssFeedDiscoveryServices = rssFeedDiscoveryServices;
        _rssFeedItemProcessors = rssFeedItemProcessors;
        _rssFeedContainerProcessors = rssFeedContainerProcessors;
        _logger = logger;
    }

    public IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds()
    {
        return BuildFeedsCore(null, default);
    }

    public IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        return BuildFeedsCore(logger, cancellationToken);
    }

    private async IAsyncEnumerable<SyndicationFeedResult?> BuildFeedsCore(ILogger? jobLogger, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var logger = jobLogger ?? _logger;

        foreach (var discoveryService in _rssFeedDiscoveryServices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var feeds = jobLogger is null
                ? discoveryService.ResolveFeeds()
                : discoveryService.ResolveFeeds(logger, cancellationToken);
            await foreach (var feedDiscoveryResult in feeds.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (feedDiscoveryResult is not { FeedContainer: not null, FeedItems: not null })
                {
                    continue;
                }

                var feedItems = feedDiscoveryResult.FeedItems.Where(item => item != null);
                foreach (var processor in _rssFeedItemProcessors)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    feedItems = processor.ManipulateEnumerable(feedItems);
                }

                yield return await CreateSyndicationFeed(feedDiscoveryResult, feedItems, logger, cancellationToken);
            }
        }
    }

    private async Task<SyndicationFeedResult?> CreateSyndicationFeed(FeedDiscoveryResult feedDiscoveryResult, IEnumerable<IRssFeedSourceItem?> sources,
        ILogger logger, CancellationToken cancellationToken)
    {
        var feedContainerSource = await PreProcessContainer(feedDiscoveryResult.FeedContainer, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // ReSharper disable once SuspiciousTypeConversion.Global - Intended.
        if (feedContainerSource is not IRssFeedContainer feedContainer)
        {
            logger.LogWarning(
                "The feed container source has not been converted to an implementation of '{feedContainerName}' during pre-processing. Either use the same object as source and destination or create an implementation of '{processorName}'.",
                nameof(IRssFeedContainer), nameof(IRssFeedContainerProcessor));

            return null;
        }

        // Finish enumerating user-supplied sources before starting any asynchronous processors.
        var items = sources.TakeWhile(_ => !cancellationToken.IsCancellationRequested).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var feedItems = await Task.WhenAll(items.Select(item => CreateSyndicationItem(item, logger, cancellationToken)));
        cancellationToken.ThrowIfCancellationRequested();
        var lastUpdatedTime = feedItems.OrderByDescending(item => item?.LastUpdatedTime).FirstOrDefault(item => item != null)?.LastUpdatedTime;
        var syndicationFeed = new SyndicationFeed(feedContainer.RssTitle, feedContainer.RssDescription, feedContainer.RssAlternateLink, feedContainer.RssId,
            lastUpdatedTime ?? feedContainer.RssLastUpdatedTime ?? DateTimeOffset.Now, feedItems.Where(item => item != null));

        await PostProcessContainer(feedContainer, syndicationFeed, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        logger.LogInformation("Built RSS feed {Title} ({FeedId}). Item count: {ItemCount}.",
            feedContainer.RssTitle, feedContainer.RssInternalId, feedItems.Count(item => item != null));
        return new SyndicationFeedResult
        {
            Id = feedContainer.RssInternalId,
            Feed = syndicationFeed,
            Language = feedDiscoveryResult.Language,
            HostNameIdentifier = feedDiscoveryResult.HostNameIdentifier
        };
    }

    private async Task<SyndicationItem?> CreateSyndicationItem(IRssFeedSourceItem? itemSource, ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var processed = await PreProcessItem(itemSource, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // ReSharper disable once SuspiciousTypeConversion.Global - Intended.
        if (processed is not IRssFeedItem item)
        {
            logger.LogWarning(
                "The item source has not been converted to an implementation of '{feedItemName}' during pre-processing. Either use the same object as source and destination or create an implementation of '{processorName}'.",
                nameof(IRssFeedItem), nameof(IRssFeedItemProcessor));

            return null;
        }

        var syndicationItem = new SyndicationItem(item.RssTitle, item.RssContent, item.RssAlternateLink, item.RssId, item.RssLastUpdatedTime ?? DateTimeOffset.Now);

        foreach (var category in item.RssCategories?.Where(category => category != null) ?? [])
        {
            syndicationItem.Categories.Add(category);
        }

        await PostProcessItem(item, syndicationItem, cancellationToken);

        return syndicationItem;
    }

    private async Task PostProcessContainer(IRssFeedContainer feedContainer, SyndicationFeed syndicationFeed, CancellationToken cancellationToken)
    {
        foreach (var rssFeedContainerProcessor in _rssFeedContainerProcessors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await rssFeedContainerProcessor.IsValidFeedModel(feedContainer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await rssFeedContainerProcessor.PostProcess(feedContainer, syndicationFeed);
            }
        }
    }

    private async Task<IRssFeedSourceBase?> PreProcessContainer(IRssFeedSourceBase? feedContainer, CancellationToken cancellationToken)
    {
        foreach (var rssFeedContainerProcessor in _rssFeedContainerProcessors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await rssFeedContainerProcessor.IsValidFeedModel(feedContainer))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            rssFeedContainerProcessor.TransformSource(ref feedContainer);
            await rssFeedContainerProcessor.PreProcess(feedContainer);
        }

        return feedContainer;
    }

    private async Task PostProcessItem(IRssFeedItem item, SyndicationItem syndicationItem, CancellationToken cancellationToken)
    {
        foreach (var rssFeedItemProcessor in _rssFeedItemProcessors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await rssFeedItemProcessor.IsValidFeedModel(item))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await rssFeedItemProcessor.PostProcess(item, syndicationItem);
            }
        }
    }

    private async Task<IRssFeedSourceBase?> PreProcessItem(IRssFeedSourceBase? item, CancellationToken cancellationToken)
    {
        foreach (var rssFeedItemProcessor in _rssFeedItemProcessors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!await rssFeedItemProcessor.IsValidFeedModel(item))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            rssFeedItemProcessor.TransformSource(ref item);
            await rssFeedItemProcessor.PreProcess(item);
        }

        return item;
    }
}
