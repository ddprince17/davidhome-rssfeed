using System.ServiceModel.Syndication;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

/// <summary>
/// Provides a contract for a storage provider that will be responsible for storing the generated RSS feed.
/// </summary>
public interface IRssFeedStorageProvider
{
    Task Save(SyndicationFeed? feed, string? internalId = null, string? language = null, string? hostNameIdentifier = null);

    /// <summary>Saves a feed with the provider's own logger.</summary>
    Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Save(feed, internalId, language, hostNameIdentifier);
    }

    /// <summary>Saves a feed using the logger and stop signal selected by the builder.</summary>
    Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier, ILogger logger, CancellationToken cancellationToken)
    {
        return Save(feed, internalId, language, hostNameIdentifier, cancellationToken);
    }

    Task<Stream?> GetSavedStream(string id, string? language, string? hostNameIdentifier);
}

/// <summary>Stores feeds with the logger type chosen at injection time.</summary>
public interface IRssFeedStorageProvider<TLogger> : IRssFeedStorageProvider where TLogger : ILogger;
