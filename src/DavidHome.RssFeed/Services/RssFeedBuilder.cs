using System.Runtime.CompilerServices;
using System.ServiceModel.Syndication;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Services;

public class RssFeedBuilder(IEnumerable<IRssFeedDiscoveryService> rssFeedDiscoveryServices, IEnumerable<IRssFeedItemProcessor> rssFeedItemProcessors,
    IEnumerable<IRssFeedContainerProcessor> rssFeedContainerProcessors, IEnumerable<IRssFeedStorageProvider> rssFeedStorageProviders,
    ILogger<RssFeedBuilder> logger)
    : RssFeedBuilder<ILogger<RssFeedBuilder>>(rssFeedDiscoveryServices, rssFeedItemProcessors, rssFeedContainerProcessors, rssFeedStorageProviders, logger)
{
    protected override IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(IRssFeedDiscoveryService discovery, CancellationToken cancellationToken)
    {
        // Ordinary discovery services keep their own logging categories.
        return cancellationToken.CanBeCanceled ? discovery.ResolveFeeds(cancellationToken) : discovery.ResolveFeeds();
    }
}

public class RssFeedBuilder<TLogger> : IRssFeedBuilder<TLogger> where TLogger : ILogger
{
    private readonly IEnumerable<IRssFeedDiscoveryService> _rssFeedDiscoveryServices;
    private readonly IEnumerable<IRssFeedItemProcessor> _rssFeedItemProcessors;
    private readonly IEnumerable<IRssFeedContainerProcessor> _rssFeedContainerProcessors;
    private readonly IRssFeedStorageProvider[] _rssFeedStorageProviders;
    private readonly TLogger _logger;

    /// <summary>Uses the Microsoft category for bare ILogger when the host has no untyped logger.</summary>
    public RssFeedBuilder(IEnumerable<IRssFeedDiscoveryService> rssFeedDiscoveryServices, IEnumerable<IRssFeedItemProcessor> rssFeedItemProcessors,
        IEnumerable<IRssFeedContainerProcessor> rssFeedContainerProcessors, IEnumerable<IRssFeedStorageProvider> rssFeedStorageProviders,
        ILogger<RssFeedBuilder> defaultLogger, TLogger? logger = default)
        : this(rssFeedDiscoveryServices, rssFeedItemProcessors, rssFeedContainerProcessors, rssFeedStorageProviders,
            logger ?? (defaultLogger is TLogger compatible ? compatible : throw new InvalidOperationException($"Register {typeof(TLogger)} to use this builder.")))
    {
    }

    public RssFeedBuilder(IEnumerable<IRssFeedDiscoveryService> rssFeedDiscoveryServices, IEnumerable<IRssFeedItemProcessor> rssFeedItemProcessors,
        IEnumerable<IRssFeedContainerProcessor> rssFeedContainerProcessors, IEnumerable<IRssFeedStorageProvider> rssFeedStorageProviders, TLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _rssFeedDiscoveryServices = rssFeedDiscoveryServices;
        _rssFeedItemProcessors = rssFeedItemProcessors;
        _rssFeedContainerProcessors = rssFeedContainerProcessors;
        _rssFeedStorageProviders = rssFeedStorageProviders.ToArray();
        _logger = logger;
    }

    public async Task GenerateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_rssFeedStorageProviders.Length == 0)
        {
            throw new InvalidOperationException("Register an RSS feed storage provider before generating feeds.");
        }

        var feedCount = 0;
        var writeCount = 0;
        _logger.LogInformation("Generating RSS feeds for {Providers}.", string.Join(", ", _rssFeedStorageProviders.Select(provider => provider.GetType().Name)));
        await foreach (var result in BuildFeeds(cancellationToken).WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result?.Feed is null)
            {
                continue;
            }

            foreach (var provider in _rssFeedStorageProviders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _logger.LogInformation("Saving feed {FeedId} for {Language} on {Site} using {Provider}.",
                    result.Id ?? result.Feed.Id, result.Language, result.HostNameIdentifier, provider.GetType().Name);
                await provider.Save(result.Feed, result.Id, result.Language, result.HostNameIdentifier, _logger, cancellationToken);
                writeCount++;
            }

            feedCount++;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (_logger is IJobLogger report)
        {
            report.Statistics = new { FeedCount = feedCount, WriteCount = writeCount };
            report.SummaryTemplate = "RSS feeds generated: {{FeedCount}}. Storage writes: {{WriteCount}}.";
        }
    }

    protected virtual IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(IRssFeedDiscoveryService discovery, CancellationToken cancellationToken)
    {
        return discovery.ResolveFeeds(_logger, cancellationToken);
    }

    public virtual async IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        foreach (var discoveryService in _rssFeedDiscoveryServices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await foreach (var feedDiscoveryResult in ResolveFeeds(discoveryService, cancellationToken).WithCancellation(cancellationToken))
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

                yield return await CreateSyndicationFeed(feedDiscoveryResult, feedItems, cancellationToken);
            }
        }
    }

    private async Task<SyndicationFeedResult?> CreateSyndicationFeed(FeedDiscoveryResult feedDiscoveryResult, IEnumerable<IRssFeedSourceItem?> sources,
        CancellationToken cancellationToken)
    {
        var feedContainerSource = await PreProcessContainer(feedDiscoveryResult.FeedContainer, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // ReSharper disable once SuspiciousTypeConversion.Global - Intended.
        if (feedContainerSource is not IRssFeedContainer feedContainer)
        {
            _logger.LogWarning(
                "The feed container source has not been converted to an implementation of '{feedContainerName}' during pre-processing. Either use the same object as source and destination or create an implementation of '{processorName}'.",
                nameof(IRssFeedContainer), nameof(IRssFeedContainerProcessor));

            return null;
        }

        // Finish enumerating user-supplied sources before starting any asynchronous processors.
        var items = sources.TakeWhile(_ => !cancellationToken.IsCancellationRequested).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        var feedItems = await Task.WhenAll(items.Select(item => CreateSyndicationItem(item, cancellationToken)));
        cancellationToken.ThrowIfCancellationRequested();
        var lastUpdatedTime = feedItems.OrderByDescending(item => item?.LastUpdatedTime).FirstOrDefault(item => item != null)?.LastUpdatedTime;
        var syndicationFeed = new SyndicationFeed(feedContainer.RssTitle, feedContainer.RssDescription, feedContainer.RssAlternateLink, feedContainer.RssId,
            lastUpdatedTime ?? feedContainer.RssLastUpdatedTime ?? DateTimeOffset.Now, feedItems.Where(item => item != null));

        await PostProcessContainer(feedContainer, syndicationFeed, cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();
        _logger.LogInformation("Built RSS feed {Title} ({FeedId}). Item count: {ItemCount}.",
            feedContainer.RssTitle, feedContainer.RssInternalId, feedItems.Count(item => item != null));
        return new SyndicationFeedResult
        {
            Id = feedContainer.RssInternalId,
            Feed = syndicationFeed,
            Language = feedDiscoveryResult.Language,
            HostNameIdentifier = feedDiscoveryResult.HostNameIdentifier
        };
    }

    private async Task<SyndicationItem?> CreateSyndicationItem(IRssFeedSourceItem? itemSource, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var processed = await PreProcessItem(itemSource, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        // ReSharper disable once SuspiciousTypeConversion.Global - Intended.
        if (processed is not IRssFeedItem item)
        {
            _logger.LogWarning(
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
