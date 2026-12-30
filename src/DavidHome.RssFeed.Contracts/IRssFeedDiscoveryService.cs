using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

public interface IRssFeedDiscoveryService
{
    IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds();

    /// <summary>Discovers feeds using the current execution's logger and stop signal.</summary>
    IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ResolveFeeds();
    }
}
