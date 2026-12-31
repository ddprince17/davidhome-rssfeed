using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

internal sealed class TestFeed : IRssFeedDiscoveryService, IRssFeedStorageProvider
{
    public ILogger? DiscoveryLogger { get; private set; }
    public ILogger? StorageLogger { get; private set; }
    public CancellationToken DiscoveryToken { get; private set; }
    public CancellationToken StorageToken { get; private set; }
    public Action<TestFeed>? OnSave { get; init; }

    public IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        DiscoveryLogger = logger;
        logger.LogInformation("Discovering news.");
        return ResolveFeeds(cancellationToken);
    }

    public IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(CancellationToken cancellationToken)
    {
        DiscoveryToken = cancellationToken;
        return ResolveFeeds();
    }

    public async IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds()
    {
        await Task.Yield();
        var source = Substitute.For<IRssFeedSourceContainer, IRssFeedContainer>();
        ((IRssFeedContainer)source).RssInternalId = "news";
        yield return new FeedDiscoveryResult { FeedContainer = source, FeedItems = [] };
    }

    public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier,
        ILogger logger, CancellationToken cancellationToken)
    {
        StorageLogger = logger;
        StorageToken = cancellationToken;
        OnSave?.Invoke(this);
        logger.LogInformation("Stored {FeedId}.", internalId);
        return Task.CompletedTask;
    }

    public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier) => throw new NotSupportedException();
    public Task<Stream?> GetSavedStream(string id, string? language, string? hostNameIdentifier) => throw new NotSupportedException();
}
