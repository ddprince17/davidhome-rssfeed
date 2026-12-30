using System.ServiceModel.Syndication;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

/// <summary>
/// Provides a contract for a storage provider that will be responsible for storing the generated RSS feed.
/// </summary>
public interface IRssFeedStorageProvider
{
    Task Save(SyndicationFeed? feed, string? internalId = null, string? language = null, string? hostNameIdentifier = null);

    /// <summary>Saves a feed for one execution. Providers can pass the token to their storage client.</summary>
    Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier, ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Save(feed, internalId, language, hostNameIdentifier);
    }

    Task<Stream?> GetSavedStream(string id, string? language, string? hostNameIdentifier);
}
