using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

public interface IRssFeedBuilder
{
    IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds();

    /// <summary>Builds feeds for one execution. Existing builders can keep implementing BuildFeeds().</summary>
    IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return BuildFeeds();
    }
}
