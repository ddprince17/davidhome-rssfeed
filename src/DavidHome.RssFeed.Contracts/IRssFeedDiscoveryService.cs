using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

public interface IRssFeedDiscoveryService
{
    IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds();

    /// <summary>Discovers feeds with the service's own logger.</summary>
    IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ResolveFeeds();
    }

    /// <summary>Discovers feeds using the current execution's logger and stop signal.</summary>
    IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        return ResolveFeeds(cancellationToken);
    }
}

/// <summary>Discovers feeds with the logger type chosen at injection time.</summary>
public interface IRssFeedDiscoveryService<TLogger> : IRssFeedDiscoveryService where TLogger : ILogger;
